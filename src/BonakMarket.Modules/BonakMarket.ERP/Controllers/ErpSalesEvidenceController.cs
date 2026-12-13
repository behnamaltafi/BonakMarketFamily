using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Logging;
using BonakMarket.Core.Security;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Services;
using BonakMarket.Web.Controllers;

namespace BonakMarket.ERP.Controllers;

[Permission("configuration.setting")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ErpSalesEvidenceController(ErpSalesWriteJournal journal, ErpOrderReconciliationService reconciliation,
    IPermissionService permissions, ErpNativeOrderQueue queue) : AdminController
{
    [HttpGet]
    public async Task<IActionResult> Index(int? orderId, string companyCode, string sourceCode, CancellationToken ct)
    {
        if (!await CanReadAsync())
            return StatusCode(403);
        if (!ModelState.IsValid)
            return BadRequest("invalid_sales_evidence_request");

        await SetViewStateAsync(orderId, companyCode, sourceCode);
        if (!orderId.HasValue)
            return View();
        if (!ValidScope(orderId.Value, companyCode, sourceCode))
            return BadRequest("invalid_sales_evidence_request");

        try
        {
            var order = await FindAuthorizedOrderAsync(orderId.Value, ct);
            if (order == null)
                return NotFound();

            var reserved = await Services.DbContext.Set<ErpSyncRun>().AsNoTracking()
                .AnyAsync(x => x.Operation == "CreateOrder" && x.CorrelationId == order.OrderGuid, ct);
            if (!reserved)
            {
                ViewBag.CanQueue = ViewBag.CanReconcile;
                return View();
            }

            var evidence = await FindNativeEvidenceAsync(order, companyCode, sourceCode, ct);
            if (evidence == null)
                return NotFound();
            await PopulateReceiptEvidenceAsync(order, evidence, ct);
            return View(evidence);
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
            return View();
        }
    }

    /// <summary>Build a local preview; no ERP write, reservation or external preview request.</summary>
    [HttpPost]
    public async Task<IActionResult> Prepare(int orderId, string companyCode, string sourceCode, string orderDate, CancellationToken ct)
    {
        if (!await CanUpdateAsync())
            return StatusCode(403);
        if (!ModelState.IsValid || !ValidScope(orderId, companyCode, sourceCode) || !TryDate(orderDate, out var date))
            return BadRequest("invalid_sales_evidence_request");

        var order = await FindAuthorizedOrderAsync(orderId, ct);
        if (order == null)
            return NotFound();

        await SetViewStateAsync(orderId, companyCode, sourceCode);
        try
        {
            ViewBag.OrderPreview = await queue.PrepareAsync(companyCode.Trim(), sourceCode.Trim(), order.Id, order.StoreId, date, ct);
            ViewBag.CanQueue = true;
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
            return RedirectToAction(nameof(Index), new { orderId, companyCode, sourceCode });
        }

        return View("Index");
    }

    /// <summary>Reserve only the explicitly reviewed local preview for the ERP scheduled worker.</summary>
    [HttpPost]
    public async Task<IActionResult> Enqueue(int orderId, string companyCode, string sourceCode, string orderDate,
        string fingerprint, bool confirmed, CancellationToken ct)
    {
        if (!await CanUpdateAsync())
            return StatusCode(403);
        if (!ModelState.IsValid || !ValidScope(orderId, companyCode, sourceCode) || !TryDate(orderDate, out var date) ||
            !confirmed || fingerprint?.Length != 64 || !fingerprint.All(Uri.IsHexDigit))
            return BadRequest("queued_order_confirmation_required");

        var order = await FindAuthorizedOrderAsync(orderId, ct);
        if (order == null)
            return NotFound();

        try
        {
            await queue.EnqueueAsync(companyCode.Trim(), sourceCode.Trim(), order.Id, order.StoreId, date, fingerprint, ct);
            Services.ActivityLogger.LogActivity(KnownActivityLogTypes.EditOrder, T("Plugins.ERP.SalesEvidence.QueuedActivity", order.Id));
            NotifySuccess(T("Plugins.ERP.SalesEvidence.QueuedMessage"));
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
        }

        return RedirectToAction(nameof(Index), new { orderId, companyCode, sourceCode });
    }

    /// <summary>Withdraw local queued intent only. An order already submitted to ERP cannot be withdrawn here.</summary>
    [HttpPost]
    public async Task<IActionResult> Withdraw(int orderId, string companyCode, string sourceCode, bool confirmed, CancellationToken ct)
    {
        if (!await CanUpdateAsync())
            return StatusCode(403);
        if (!ModelState.IsValid || !ValidScope(orderId, companyCode, sourceCode) || !confirmed)
            return BadRequest("queued_order_confirmation_required");

        var order = await FindAuthorizedOrderAsync(orderId, ct);
        if (order == null)
            return NotFound();

        try
        {
            await queue.WithdrawAsync(companyCode.Trim(), sourceCode.Trim(), order.OrderGuid, order.Id, order.StoreId, ct);
            Services.ActivityLogger.LogActivity(KnownActivityLogTypes.EditOrder, T("Plugins.ERP.SalesEvidence.WithdrawnActivity", order.Id));
            NotifySuccess(T("Plugins.ERP.SalesEvidence.WithdrawnMessage"));
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
        }

        return RedirectToAction(nameof(Index), new { orderId, companyCode, sourceCode });
    }

    [HttpPost]
    public async Task<IActionResult> Reconcile(int orderId, string companyCode, string sourceCode, CancellationToken ct)
    {
        if (!await CanUpdateAsync())
            return StatusCode(403);
        if (!ModelState.IsValid || !ValidScope(orderId, companyCode, sourceCode))
            return BadRequest("invalid_sales_evidence_request");

        try
        {
            var order = await FindAuthorizedOrderAsync(orderId, ct);
            if (order == null)
                return NotFound();
            var evidence = await FindNativeEvidenceAsync(order, companyCode, sourceCode, ct);
            if (evidence == null)
                return NotFound();

            await reconciliation.ReconcileAsync(evidence.Evidence.CompanyCode, evidence.Evidence.SourceCode,
                evidence.Evidence.CorrelationId, ct);
            NotifySuccess(T("Plugins.ERP.SalesEvidence.ReconciledMessage"));
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
        }

        return RedirectToAction(nameof(Index), new { orderId, companyCode, sourceCode });
    }

    private async Task PopulateReceiptEvidenceAsync(OrderScope order, ErpSalesEvidenceResult evidence, CancellationToken ct)
    {
        if (evidence.Evidence.Payment != null)
        {
            var paymentId = evidence.Evidence.Payment.PaymentId;
            if (await Services.DbContext.Set<ErpSyncRun>().AsNoTracking()
                .AnyAsync(x => x.Operation == "CreateReceipt" && x.CorrelationId == paymentId, ct))
            {
                ViewBag.ReceiptRequested = true;
                try
                {
                    var receipt = await journal.GetEvidenceAsync(evidence.Evidence.CompanyCode, evidence.Evidence.SourceCode,
                        "CreateReceipt", paymentId, ct);
                    if (receipt.Evidence.Payment != evidence.Evidence.Payment ||
                        receipt.Evidence.LocalOrderId != order.Id || receipt.Evidence.StoreId != order.StoreId)
                        throw new ErpIntegrationException("erp_receipt_order_evidence_mismatch");
                    ViewBag.ReceiptEvidence = receipt;
                }
                catch (ErpIntegrationException ex)
                {
                    NotifyError(ErpErrorMessages.Describe(T, ex.Code));
                }
            }
        }
    }

    private async Task SetViewStateAsync(int? orderId, string companyCode, string sourceCode)
    {
        ViewBag.OrderId = orderId;
        ViewBag.CompanyCode = companyCode;
        ViewBag.SourceCode = sourceCode;
        ViewBag.CanReconcile = await permissions.AuthorizeAsync(Permissions.Order.Update);
        ViewBag.CanQueue = false;
    }

    private async Task<OrderScope> FindAuthorizedOrderAsync(int orderId, CancellationToken ct)
    {
        // Use the same native store authorization predicate as the order administration list.
        var stores = await Services.StoreMappingService.GetAuthorizedStoreIdsAsync("Customer", Services.WorkContext.CurrentCustomer.Id);
        var order = await Services.DbContext.Orders.AsNoTracking().ApplyCustomerFilter(stores)
            .Where(x => x.Id == orderId && !x.Deleted)
            .Select(x => new OrderScope(x.Id, x.StoreId, x.OrderGuid)).SingleOrDefaultAsync(ct);
        return order == null || order.OrderGuid == Guid.Empty ? null : order;
    }

    private async Task<ErpSalesEvidenceResult> FindNativeEvidenceAsync(OrderScope order, string companyCode, string sourceCode, CancellationToken ct)
    {
        var evidence = await journal.GetEvidenceAsync(companyCode.Trim(), sourceCode.Trim(), "CreateOrder", order.OrderGuid, ct);
        if (evidence.Evidence.LocalOrderId != order.Id || evidence.Evidence.StoreId != order.StoreId)
            return null;

        return evidence;
    }

    private static bool ValidScope(int orderId, string companyCode, string sourceCode)
        => orderId > 0 && !string.IsNullOrWhiteSpace(companyCode) && companyCode.Length <= 80 &&
            !string.IsNullOrWhiteSpace(sourceCode) && sourceCode.Length <= 80;

    private static bool TryDate(string value, out DateOnly date)
        => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private async Task<bool> CanReadAsync()
        => Services.WorkContext.CurrentImpersonator == null &&
            await permissions.AuthorizeAsync(Permissions.Order.Read);

    private async Task<bool> CanUpdateAsync()
        => await CanReadAsync() && await permissions.AuthorizeAsync(Permissions.Order.Update);

    private sealed record OrderScope(int Id, int StoreId, Guid OrderGuid);
}
