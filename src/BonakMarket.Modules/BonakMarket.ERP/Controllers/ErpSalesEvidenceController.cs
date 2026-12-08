using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Security;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Services;
using BonakMarket.Web.Controllers;

namespace BonakMarket.ERP.Controllers;

[Permission("configuration.setting")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ErpSalesEvidenceController(ErpSalesWriteJournal journal, ErpOrderReconciliationService reconciliation,
    IPermissionService permissions) : AdminController
{
    [HttpGet]
    public async Task<IActionResult> Index(int? orderId, string companyCode, string sourceCode, CancellationToken ct)
    {
        if (!await CanReadAsync())
            return StatusCode(403);

        ViewBag.OrderId = orderId;
        ViewBag.CompanyCode = companyCode;
        ViewBag.SourceCode = sourceCode;
        ViewBag.CanReconcile = await permissions.AuthorizeAsync(Permissions.Order.Update);

        if (!ModelState.IsValid)
            return BadRequest("invalid_sales_evidence_request");
        if (!orderId.HasValue)
            return View();
        if (!ValidScope(orderId.Value, companyCode, sourceCode))
            return BadRequest("invalid_sales_evidence_request");

        try
        {
            var evidence = await FindNativeEvidenceAsync(orderId.Value, companyCode, sourceCode, ct);
            if (evidence == null)
                return NotFound();
            return View(evidence);
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ex.Code);
            return View();
        }
    }

    [HttpPost]
    public async Task<IActionResult> Reconcile(int orderId, string companyCode, string sourceCode, CancellationToken ct)
    {
        if (!await CanReadAsync() || !await permissions.AuthorizeAsync(Permissions.Order.Update))
            return StatusCode(403);
        if (!ModelState.IsValid || !ValidScope(orderId, companyCode, sourceCode))
            return BadRequest("invalid_sales_evidence_request");

        try
        {
            var evidence = await FindNativeEvidenceAsync(orderId, companyCode, sourceCode, ct);
            if (evidence == null)
                return NotFound();

            await reconciliation.ReconcileAsync(evidence.Evidence.CompanyCode, evidence.Evidence.SourceCode,
                evidence.Evidence.CorrelationId, ct);
            NotifySuccess(T("Plugins.ERP.SalesEvidence.ReconciledMessage"));
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ex.Code);
        }

        return RedirectToAction(nameof(Index), new { orderId, companyCode, sourceCode });
    }

    private async Task<ErpSalesEvidenceResult> FindNativeEvidenceAsync(int orderId, string companyCode, string sourceCode, CancellationToken ct)
    {
        // Use the same native store authorization predicate as the order administration list.
        var stores = await Services.StoreMappingService.GetAuthorizedStoreIdsAsync("Customer", Services.WorkContext.CurrentCustomer.Id);
        var order = await Services.DbContext.Orders.AsNoTracking().ApplyCustomerFilter(stores)
            .Where(x => x.Id == orderId && !x.Deleted)
            .Select(x => new { x.Id, x.StoreId, x.OrderGuid }).SingleOrDefaultAsync(ct);
        if (order == null || order.OrderGuid == Guid.Empty)
            return null;

        var evidence = await journal.GetEvidenceAsync(companyCode.Trim(), sourceCode.Trim(), "CreateOrder", order.OrderGuid, ct);
        if (evidence.Evidence.LocalOrderId != order.Id || evidence.Evidence.StoreId != order.StoreId)
            return null;

        return evidence;
    }

    private static bool ValidScope(int orderId, string companyCode, string sourceCode)
        => orderId > 0 && !string.IsNullOrWhiteSpace(companyCode) && companyCode.Length <= 80 &&
            !string.IsNullOrWhiteSpace(sourceCode) && sourceCode.Length <= 80;

    private async Task<bool> CanReadAsync()
        => Services.WorkContext.CurrentImpersonator == null &&
            await permissions.AuthorizeAsync(Permissions.Order.Read);
}
