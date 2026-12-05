using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using BonakMarket.Collections;
using BonakMarket.Core.Identity;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.Web.Models.DataGrid;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.Web.Controllers;

namespace BonakMarket.PaymentGateway.Controllers;

/// <summary>Native provider configuration; never displays or returns stored credentials.</summary>
[RequireHttps]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PardakhtNovinController(
    PardakhtNovinConfigurationService configurations) : AdminController
{
    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public IActionResult Configure()
        => RedirectToAction("Configure", "PaymentGatewayAdmin", new { area = "Admin", provider = "pna" });

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> Configure([FromForm] PardakhtNovinConfigurationModel model, CancellationToken cancellationToken)
    {
        var pin = model.NewCorporationPin;
        model.NewCorporationPin = null;
        bool valid = ModelState.IsValid;

        // A password must never be rendered from attempted ModelState values, even on failure.
        ModelState.Clear();
        var store = GetSelectedStore();
        if (!valid || store == null || model.StoreId != store.Id)
        {
            NotifyError(T("Plugins.PaymentGateway.Configuration.StaleConfiguration"));
            return RedirectToAction(nameof(Configure));
        }

        var result = await configurations.SaveAsync(store.Id, model.ExpectedConfigurationId, pin, cancellationToken);
        if (result == MerchantConfigurationStatus.Saved)
        {
            return RedirectToAction(nameof(Configure));
        }

        NotifyError(T("Plugins.PaymentGateway.Configuration." + result));
        return RedirectToAction(nameof(Configure));
    }

    /// <summary>Read-only reconciliation worklist for the selected native admin store.</summary>
    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Reconciliation([FromServices] IPermissionService permissions, string provider = "all")
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }

        if (provider is not ("all" or "pna" or "zarinpal" or "behpardakht"))
        {
            return NotFound();
        }

        var store = GetSelectedStore();
        ViewBag.ProviderFilter = provider;
        ViewBag.HasStore = store != null && store.Id > 0;
        return View(new PaymentReconciliationRowModel());
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> ReconciliationData(GridCommand command,
        [FromServices] PaymentReconciliationQueries queries, [FromServices] IPermissionService permissions,
        CancellationToken cancellationToken, string provider = "all")
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }

        var store = GetSelectedStore();
        if (store == null || store.Id <= 0)
        {
            return BadRequest();
        }

        if (command == null || !ModelState.IsValid || provider is not ("all" or "pna" or "zarinpal" or "behpardakht"))
        {
            return BadRequest();
        }

        command.Page = Math.Clamp(command.Page, 1, 100000);
        command.PageSize = Math.Clamp(command.PageSize, 1, 100);
        // Fixed ordering: oldest unresolved attempts first. Ignore client sorting/filtering.
        cancellationToken.ThrowIfCancellationRequested();
        var page = await queries.Candidates(store.Id, DateTime.UtcNow, provider)
            .OrderBy(x => x.UpdatedOnUtc).ThenBy(x => x.Id).ToPagedList(command).LoadAsync();
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var row in page)
        {
            row.ProviderLabel = T("Plugins.PaymentGateway.Dashboard.Provider." + row.Provider).Value;
            row.ReasonLabel = T("Plugins.PaymentGateway.Reconciliation.Reason." + row.Reason).Value;
        }

        return Json(new GridModel<PaymentReconciliationRowModel>(page) { Total = page.TotalCount });
    }

    private Store GetSelectedStore()
    {
        var allStores = Services.StoreContext.GetAllStores();
        if (allStores.Count == 1)
        {
            return allStores.First();
        }

        int storeId = Services.WorkContext.CurrentCustomer.GenericAttributes.AdminAreaStoreScopeConfiguration;
        return storeId > 0 ? allStores.FirstOrDefault(x => x.Id == storeId) : null;
    }

}
