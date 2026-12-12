using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Collections;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Providers.Behpardakht;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.Web.Controllers;
using BonakMarket.Web.Models.DataGrid;

namespace BonakMarket.PaymentGateway.Controllers;

/// <summary>Unified store-scoped configuration, using native permissions and provider activation state.</summary>
[RequireHttps]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PaymentGatewayAdminController(PaymentGatewayAdminService configuration, IPermissionService permissions) : AdminController
{
    private const string ResourcePrefix = "Plugins.PaymentGateway.";

    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Configure(string provider = "pna", CancellationToken ct = default)
    {
        if (!PaymentGatewayCatalog.IsProvider(provider))
        {
            return NotFound();
        }

        var model = await BuildModelAsync(provider, ct);
        ViewBag.CanReconcile = model.CanReconcile;
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> Save([FromQuery] string provider,
        [FromForm] PaymentGatewayCredentialInputModel input, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(Permissions.Configuration.PaymentMethod.Read))
        {
            return Forbid();
        }

        if (!PaymentGatewayCatalog.IsProvider(provider))
        {
            return NotFound();
        }

        if (input == null)
        {
            return BadRequest();
        }

        var credential = provider == "behpardakht"
            ? JsonSerializer.Serialize(new BehpardakhtCredentials { TerminalId = input.TerminalId,
                UserName = input.MerchantUserName, Password = input.Credential,
                StandardSaleAmountConfirmed = input.StandardSaleAmountConfirmed,
                RefundContractConfirmed = input.RefundContractConfirmed })
            : input.Credential;
        input.MerchantUserName = null;
        input.Credential = null;
        bool valid = ModelState.IsValid;
        ModelState.Clear(); // Never echo submitted credentials or binding values.
        var store = GetSelectedStore();
        MerchantConfigurationStatus result;
        if (!valid || store == null || store.Id <= 0 || store.Id != input.StoreId)
        {
            result = MerchantConfigurationStatus.StaleConfiguration;
        }
        else
        {
            result = await configuration.SaveCredentialAsync(provider, store.Id, input.ExpectedConfigurationId, credential, ct);
        }

        if (result == MerchantConfigurationStatus.Saved)
        {
            NotifySuccess(T("Admin.Common.DataSuccessfullySaved"));
            return RedirectToAction(nameof(Configure), new { provider });
        }

        var resource = result == MerchantConfigurationStatus.InvalidCredential && provider == "behpardakht"
            ? ResourcePrefix + "Dashboard.InvalidBehpardakhtCredentials"
            : result == MerchantConfigurationStatus.InvalidCredential && provider == "zarinpal"
            ? ResourcePrefix + "Dashboard.InvalidMerchantId"
            : ResourcePrefix + "Configuration." + result;
        ModelState.AddModelError(string.Empty, T(resource).Value);
        var model = await BuildModelAsync(provider, ct);
        ViewBag.CanReconcile = model.CanReconcile;
        return View(nameof(Configure), model);
    }

    /// <summary>Shows all attempts for a selected provider and the selected native admin store.</summary>
    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> History(string provider = "all")
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }

        if (!PaymentGatewayCatalog.IsFilter(provider))
        {
            return NotFound();
        }

        ViewBag.CanReconcile = true;
        ViewBag.ProviderFilter = provider;
        ViewBag.HasStore = GetSelectedStore()?.Id > 0;
        return View(new PaymentHistoryRowModel());
    }

    /// <summary>Returns a bounded, safe history projection. No bank or order mutation occurs.</summary>
    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> HistoryData(GridCommand command, PaymentHistoryFilterModel filter, string provider,
        [FromServices] PaymentHistoryQueries queries, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }

        var store = GetSelectedStore();
        if (store == null || store.Id <= 0 || !PaymentGatewayCatalog.IsFilter(provider) ||
            command == null || filter == null || !filter.IsValid() || !ModelState.IsValid)
        {
            return BadRequest();
        }

        ClampGridCommand(command);
        ct.ThrowIfCancellationRequested();
        var page = await queries.Rows(store.Id, provider, filter).OrderByDescending(x => x.CreatedOnUtc)
            .ThenByDescending(x => x.Id).ToPagedList(command).LoadAsync();
        ct.ThrowIfCancellationRequested();
        foreach (var row in page)
        {
            row.DetailsUrl = Url.Action(nameof(Details), new { paymentId = row.PaymentId });
            row.ProviderLabel = T(PaymentGatewayCatalog.ResourceKey(row.Provider)).Value;
            row.StatusLabel = T(ResourcePrefix + "History.Attempt." + (PaymentAttemptStatus)row.Status).Value;
            row.ApplicationStatusLabel = T(ResourcePrefix + "History.Application." +
                (PaymentApplicationStatus)row.ApplicationStatus).Value;
        }

        return Json(new GridModel<PaymentHistoryRowModel>(page) { Total = page.TotalCount });
    }

    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Index([FromServices] PaymentHistoryQueries history,
        [FromServices] PaymentReconciliationQueries reconciliation, CancellationToken ct)
    {
        var model = await BuildModelAsync(PaymentGatewayCatalog.PardakhtNovin, ct);
        ViewBag.CanReconcile = model.CanReconcile;
        if (model.StoreId > 0 && model.CanReconcile)
        {
            var now = DateTime.UtcNow;
            var rows = history.Rows(model.StoreId, PaymentGatewayCatalog.All);
            model.AttemptsLastDay = await rows.CountAsync(x => x.CreatedOnUtc >= now.AddDays(-1), ct);
            model.AppliedLastDay = await rows.CountAsync(x =>
                x.ApplicationStatus == (int)PaymentApplicationStatus.Applied && x.CreatedOnUtc >= now.AddDays(-1), ct);
            model.AwaitingPayment = await rows.CountAsync(x => x.Status == (int)PaymentAttemptStatus.AwaitingPayment, ct);
            model.RequiresReview = await reconciliation.Candidates(model.StoreId, now).CountAsync(ct);
        }
        return View(model);
    }

    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Details(Guid paymentId, [FromServices] PaymentHistoryQueries queries, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }
        var store = GetSelectedStore();
        if (store == null || paymentId == Guid.Empty)
        {
            return NotFound();
        }
        var model = await queries.DetailsAsync(store.Id, paymentId, ct);
        if (model == null)
        {
            return NotFound();
        }
        ViewBag.CanReconcile = true;
        return View(model);
    }

    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Refunds(Guid paymentId, int page,
        [FromServices] IPaymentRefundService refunds, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }

        var store = GetSelectedStore();
        if (store == null || paymentId == Guid.Empty)
        {
            return NotFound();
        }

        int actor = Services.WorkContext.CurrentCustomer.Id;
        var model = await refunds.GetPageAsync(store.Id, paymentId, page, actor, ct);
        if (model == null)
        {
            return NotFound();
        }

        model.CanManage = await CanManageRefundsAsync();
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> CreateRefund(Guid paymentId, Guid key, long amount,
        [FromServices] IPaymentRefundService refunds, CancellationToken ct)
        => await RunRefundActionAsync(paymentId,
            (storeId, actor) => refunds.CreateAsync(storeId, paymentId, key, amount, actor, ct), ct);

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> CancelRefund(Guid paymentId, Guid refundId, Guid revision,
        [FromServices] IPaymentRefundService refunds, CancellationToken ct)
        => await RunRefundActionAsync(paymentId,
            (storeId, actor) => refunds.CancelAsync(storeId, paymentId, refundId, revision, actor, ct), ct);

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> SubmitRefund(Guid paymentId, Guid refundId, Guid revision, bool acknowledge,
        [FromServices] IPaymentRefundService refunds, CancellationToken ct)
        => await RunRefundActionAsync(paymentId,
            (storeId, actor) => acknowledge
                ? refunds.SubmitAsync(storeId, paymentId, refundId, revision, actor, ct)
                : Task.FromResult(false), ct);

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> ReviewRefund(Guid paymentId, Guid refundId, Guid revision,
        long bankRequestId, long amount, string outcome, string tracking, string evidence, bool acknowledge,
        [FromServices] IPaymentRefundService refunds, CancellationToken ct)
        => await RunRefundActionAsync(paymentId,
            (storeId, actor) => acknowledge && (outcome is "completed" or "not-executed")
                ? refunds.ReviewAsync(storeId, paymentId, refundId, revision, bankRequestId, amount,
                    outcome == "completed", tracking, evidence, actor, ct)
                : Task.FromResult(false), ct);

    private async Task<bool> CanManageRefundsAsync()
        => await permissions.AuthorizeAsync(Permissions.Configuration.PaymentMethod.Read) &&
            await permissions.AuthorizeAsync(Permissions.Configuration.PaymentMethod.Update) &&
            await permissions.AuthorizeAsync(Permissions.Order.Read) &&
            await permissions.AuthorizeAsync(Permissions.Order.Update);

    private async Task<IActionResult> RunRefundActionAsync(Guid paymentId, Func<int, int, Task<bool>> action, CancellationToken ct)
    {
        if (!await CanManageRefundsAsync())
        {
            return Forbid();
        }

        var store = GetSelectedStore();
        if (store == null || paymentId == Guid.Empty)
        {
            return NotFound();
        }

        bool success = false;
        if (ModelState.IsValid)
        {
            try
            {
                success = await action(store.Id, Services.WorkContext.CurrentCustomer.Id);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // A failed/uncertain financial operation must be checked in history, not retried.
            }
        }

        if (success)
        {
            NotifySuccess(T(ResourcePrefix + "Refund.Saved"));
        }
        else
        {
            NotifyError(T(ResourcePrefix + "Refund.NotSaved"));
        }

        return RedirectToAction(nameof(Refunds), new { paymentId });
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Inquiry(Guid paymentId,
        [FromServices] PaymentHistoryQueries queries, [FromServices] IPardakhtNovinInquiryService inquiry, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }

        var store = GetSelectedStore();
        if (store == null || paymentId == Guid.Empty)
        {
            return NotFound();
        }
        var model = await queries.DetailsAsync(store.Id, paymentId, ct);
        if (model == null || model.Provider != PaymentGatewayCatalog.PardakhtNovin)
        {
            return NotFound();
        }

        try
        {
            var result = await inquiry.ReadAsync(store.Id, paymentId, ct);
            ViewBag.InquiryStatus = result?.BankStatus;
            ViewBag.InquiryAmount = result?.ReportedAmount;
            ViewBag.InquiryMatches = result?.MatchesAmount == true;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Do not expose bank response, merchant configuration, or exception text.
            ViewBag.InquiryStatus = null;
        }
        ViewBag.InquiryAttempted = true;
        ViewBag.CanReconcile = true;
        return View(nameof(Details), model);
    }

    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Reconciliation(string provider = "all")
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }
        if (!PaymentGatewayCatalog.IsFilter(provider))
        {
            return NotFound();
        }
        ViewBag.CanReconcile = true;
        ViewBag.ProviderFilter = provider;
        ViewBag.HasStore = GetSelectedStore()?.Id > 0;
        return View(new PaymentReconciliationRowModel());
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> ReconciliationData(GridCommand command, string provider,
        [FromServices] PaymentReconciliationQueries queries, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }
        var store = GetSelectedStore();
        if (store == null || store.Id <= 0 || !PaymentGatewayCatalog.IsFilter(provider) ||
            command == null || !ModelState.IsValid)
        {
            return BadRequest();
        }
        ClampGridCommand(command);
        ct.ThrowIfCancellationRequested();
        var page = await queries.Candidates(store.Id, DateTime.UtcNow, provider)
            .OrderBy(x => x.UpdatedOnUtc).ThenBy(x => x.Id).ToPagedList(command).LoadAsync();
        ct.ThrowIfCancellationRequested();
        foreach (var row in page)
        {
            row.DetailsUrl = Url.Action(nameof(Details), new { paymentId = row.PaymentId });
            row.ProviderLabel = T(PaymentGatewayCatalog.ResourceKey(row.Provider)).Value;
            row.ReasonLabel = T(ResourcePrefix + "Reconciliation.Reason." + row.Reason).Value;
        }
        return Json(new GridModel<PaymentReconciliationRowModel>(page) { Total = page.TotalCount });
    }

    private static void ClampGridCommand(GridCommand command)
    {
        command.Page = Math.Clamp(command.Page, 1, 100000);
        command.PageSize = Math.Clamp(command.PageSize, 1, 100);
    }

    private Store GetSelectedStore()
    {
        var stores = Services.StoreContext.GetAllStores();
        if (stores.Count == 1)
        {
            return stores.First();
        }

        int storeId = Services.WorkContext.CurrentCustomer.GenericAttributes.AdminAreaStoreScopeConfiguration;
        return storeId > 0 ? stores.FirstOrDefault(x => x.Id == storeId) : null;
    }

    private Task<PaymentGatewayAdminModel> BuildModelAsync(string provider, CancellationToken ct)
        => configuration.BuildModelAsync(provider, GetSelectedStore(), ct);
}
