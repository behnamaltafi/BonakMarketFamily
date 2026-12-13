using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Security;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Services;
using BonakMarket.ERP.Models;
using BonakMarket.Web.Controllers;

namespace BonakMarket.ERP.Controllers;

[Permission("configuration.setting")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ErpCustomerMappingsController(ErpCustomerMappingService mappings, IPermissionService permissions) : AdminController
{
    [HttpGet]
    public async Task<IActionResult> Index(string companyCode, int? customerId, ErpCustomerSyncStatus? status,
        string externalId, int page = 1, CancellationToken ct = default)
    {
        if (!await CanReadAsync()) return StatusCode(403);
        if (!ModelState.IsValid) return BadRequest("invalid_mapping_filter");
        try
        {
            var rows = await mappings.GetPageAsync(companyCode, customerId, status, externalId, page, 25, ct);
            // Include historical companies in the filter, but only enabled customer routes in the lookup form.
            var db = Services.DbContext;
            ViewBag.FilterCompanies = await db.Set<ErpConnection>().AsNoTracking().Select(x => x.CompanyCode)
                .Union(db.Set<ErpCustomerMapping>().AsNoTracking().Select(x => x.CompanyCode))
                .OrderBy(x => x).ToListAsync(ct);
            ViewBag.LookupCompanies = await (from route in db.Set<ErpOperationConfiguration>().AsNoTracking()
                join connection in db.Set<ErpConnection>().AsNoTracking() on route.ConnectionId equals connection.Id
                where route.Operation == "Customers" && route.Enabled && connection.Enabled && route.CompanyCode == connection.CompanyCode
                select route.CompanyCode).Distinct().OrderBy(x => x).ToListAsync(ct);
            return View(new ErpCustomerMappingsModel(rows, companyCode, customerId, status, externalId,
                await permissions.AuthorizeAsync(Permissions.Customer.Update)));
        }
        catch (ErpIntegrationException ex)
        {
            return BadRequest(new { error = ex.Code });
        }
    }

    [HttpPost]
    public async Task<IActionResult> ProfilePreview(int customerId, string companyCode, string expectedSource, Guid revision, CancellationToken ct)
    {
        if (!await CanReadAsync()) return StatusCode(403);
        if (!ModelState.IsValid || customerId <= 0 || string.IsNullOrWhiteSpace(companyCode) || companyCode.Length > 80 ||
            string.IsNullOrWhiteSpace(expectedSource) || expectedSource.Length > 80 || revision == Guid.Empty)
            return BadRequest("invalid_mapping_request");

        try
        {
            var preview = await mappings.GetProfilePreviewAsync(customerId, companyCode.Trim(), ct, expectedSource, revision);
            return View("ProfilePreview", preview);
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
            return RedirectToAction(nameof(Index), new { companyCode, customerId });
        }
    }

    [HttpGet]
    public async Task<IActionResult> History(int mappingId, string status, int page = 1, CancellationToken ct = default)
    {
        if (!await CanReadAsync()) return StatusCode(403);
        if (!ModelState.IsValid) return BadRequest("invalid_history_filter");
        try
        {
            var rows = await mappings.GetHistoryAsync(mappingId, status, page, ct);
            return View(new ErpCustomerHistoryModel(mappingId, status, rows));
        }
        catch (ErpIntegrationException ex)
        {
            return BadRequest(new { error = ex.Code });
        }
    }

    [HttpPost]
    public async Task<IActionResult> Lookup(int customerId, string companyCode, string expectedSource, CancellationToken ct)
    {
        if (!await CanUpdateAsync()) return StatusCode(403);
        if (!ModelState.IsValid || customerId <= 0 || string.IsNullOrWhiteSpace(companyCode) || companyCode.Length > 80)
            return BadRequest("invalid_mapping_request");
        try
        {
            var result = await mappings.LookupCustomerAsync(customerId, companyCode.Trim(), ct, expectedSource);
            return View("Review", result);
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
            return RedirectToAction(nameof(Index), new { companyCode, customerId });
        }
    }

    [HttpPost]
    public async Task<IActionResult> CancelRetry(int id, Guid revision, CancellationToken ct)
    {
        if (!await CanUpdateAsync()) return StatusCode(403);
        if (!ValidMappingRevision(id, revision))
            return BadRequest("invalid_mapping_request");
        try { await mappings.CancelLookupRetryAsync(id, revision, ct); }
        catch (ErpIntegrationException ex) { NotifyError(ErpErrorMessages.Describe(T, ex.Code)); }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Link(int id, Guid revision, string externalId, bool confirmed, CancellationToken ct)
    {
        if (!await CanUpdateAsync()) return StatusCode(403);
        if (!ValidMappingRevision(id, revision) || !confirmed || string.IsNullOrWhiteSpace(externalId) || externalId.Length > 150)
            return BadRequest("mapping_review_confirmation_required");
        try
        {
            await mappings.LinkCustomerAsync(id, revision, externalId, Services.WorkContext.CurrentCustomer.Id, ct);
            NotifySuccess(T("Plugins.ERP.CustomerMappings.LinkedMessage"));
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Unlink(int id, Guid revision, bool confirmed, CancellationToken ct)
    {
        if (!await CanUpdateAsync()) return StatusCode(403);
        if (!ValidMappingRevision(id, revision) || !confirmed)
            return BadRequest("mapping_review_confirmation_required");
        try
        {
            await mappings.UnlinkCustomerAsync(id, revision, Services.WorkContext.CurrentCustomer.Id, ct);
            NotifySuccess(T("Plugins.ERP.CustomerMappings.UnlinkedMessage"));
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ConfirmNotCreated(int id, Guid revision, bool confirmed, CancellationToken ct)
    {
        if (!await CanUpdateAsync()) return StatusCode(403);
        if (!ValidMappingRevision(id, revision) || !confirmed)
            return BadRequest("mapping_review_confirmation_required");
        try
        {
            await mappings.ConfirmNotCreatedAsync(id, revision, Services.WorkContext.CurrentCustomer.Id, ct);
            NotifySuccess(T("Plugins.ERP.CustomerMappings.AbsenceMessage"));
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(ErpErrorMessages.Describe(T, ex.Code));
        }
        return RedirectToAction(nameof(Index));
    }

    private bool ValidMappingRevision(int id, Guid revision)
        => ModelState.IsValid && id > 0 && revision != Guid.Empty;

    private async Task<bool> CanReadAsync()
        => Services.WorkContext.CurrentImpersonator == null &&
            await permissions.AuthorizeAsync(Permissions.Customer.Read);

    private async Task<bool> CanUpdateAsync()
        => await CanReadAsync() && await permissions.AuthorizeAsync(Permissions.Customer.Update);
}
