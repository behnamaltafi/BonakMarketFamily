using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Tax;
using BonakMarket.Core.Data;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Models;
using BonakMarket.ERP.Providers.Varanegar;
using BonakMarket.ERP.Services;
using BonakMarket.Web.Controllers;

namespace BonakMarket.ERP.Controllers;

[Permission("configuration.setting")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ErpContractPricingController(SmartDbContext db, ErpProviderResolver providers,
    ErpOperationRouter router, ErpOperationLock locks) : AdminController
{
    /// <summary>Read the saved customer pricing settings and schedule without calling the ERP.</summary>
    [HttpGet]
    public async Task<IActionResult> Index(int id, CancellationToken ct)
    {
        if (!await Services.Permissions.AuthorizeAsync(Permissions.Catalog.Product.Update)) return StatusCode(403);
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (connection == null) return NotFound();
        if (connection.Provider != "Varanegar") return BadRequest("unsupported_provider_operation");
        var settings = ErpSettingsJson.Read<VaranegarSettings>(connection.ProviderSettingsJson);
        var policy = settings.ContractPricing;
        var route = await Routes(connection.CompanyCode).AsNoTracking().SingleOrDefaultAsync(ct);
        var model = new ContractPricingModel
        {
            Id = id, ConfigurationVersion = connection.ConfigurationVersion, RouteRevision = route?.Revision,
            Enabled = policy.Enabled && route?.Enabled == true && route.ScheduleEnabled && route.ConnectionId == id,
            StoreId = policy.StoreId, SemanticsVerified = policy.SemanticsVerified,
            NativeFallbackApproved = policy.NativeFallbackApproved, IncludesTax = policy.IncludesTax,
            DateCalendar = policy.DateCalendar ?? "Persian", BusinessTimeZone = policy.BusinessTimeZone ?? "Asia/Tehran",
            MaxAgeMinutes = policy.MaxAgeMinutes, IntervalMinutes = route?.IntervalMinutes ?? 60,
            BatchSize = Math.Min(10, route?.BatchSize ?? 5),
            CompanyCode = connection.CompanyCode, SourceCode = connection.SourceCode, ConnectionName = connection.Name,
            PriceCurrencyCode = settings.PriceCurrencyCode,
            NativeSmallestUnitId = settings.CatalogApplication.NativeSmallestUnitId,
            ErpSmallestUnitName = settings.CatalogApplication.ErpSmallestUnitName,
            NativePackUnitId = settings.CatalogApplication.NativePackUnitId,
            ErpPackUnitName = settings.CatalogApplication.ErpPackUnitName,
            OtherConnectionEnabled = route?.Enabled == true && route.ConnectionId != id,
            ConnectionEnabled = connection.Enabled,
            Stores = await db.Set<Store>().AsNoTracking().OrderBy(x => x.Id)
                .Select(x => new ContractPricingStore(x.Id, x.Name)).ToListAsync(ct),
            Runs = await db.Set<ErpSyncRun>().AsNoTracking().Where(x => x.ConnectionId == id &&
                x.Operation == ErpContractPriceSync.Operation).OrderByDescending(x => x.Id).Take(10).ToListAsync(ct)
        };
        return View(model);
    }

    /// <summary>Change only the opted-in contract-price route and its provider policy.</summary>
    [HttpPost]
    public async Task<IActionResult> Save(ContractPricingModel model, CancellationToken ct)
    {
        if (!await Services.Permissions.AuthorizeAsync(Permissions.Catalog.Product.Update)) return StatusCode(403);
        if (!ModelState.IsValid || model.Id <= 0) return BadRequest("invalid_contract_pricing_settings");
        var initial = await db.Set<ErpConnection>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == model.Id, ct);
        if (initial == null) return NotFound();
        if (initial.Provider != "Varanegar") return BadRequest("unsupported_provider_operation");

        try
        {
            await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.CompanyCode), ct);
            using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var connection = await db.Set<ErpConnection>().SingleAsync(x => x.Id == model.Id, ct);
            var route = await Routes(connection.CompanyCode).SingleOrDefaultAsync(ct);
            if (connection.ConfigurationVersion != model.ConfigurationVersion || route?.Revision != model.RouteRevision)
                return Conflict("connection_changed_reload");
            if (model.Enabled)
            {
                if (!connection.Enabled) throw new ErpIntegrationException("connection_disabled");
                var settings = ErpSettingsJson.Read<VaranegarSettings>(connection.ProviderSettingsJson);
                var before = ErpSettingsJson.Write(settings);
                settings.ContractPricing = new ErpContractPricingSettings
                {
                    Enabled = true, StoreId = model.StoreId, SemanticsVerified = model.SemanticsVerified,
                    NativeFallbackApproved = model.NativeFallbackApproved, IncludesTax = model.IncludesTax,
                    DateCalendar = model.DateCalendar, BusinessTimeZone = model.BusinessTimeZone?.Trim(),
                    MaxAgeMinutes = model.MaxAgeMinutes
                };
                ErpContractPricePolicy.Validate(settings.ContractPricing, settings.CatalogApplication, settings.PriceCurrencyCode);
                if (!await db.Set<Store>().AsNoTracking().AnyAsync(x => x.Id == model.StoreId.Value, ct) ||
                    Services.CurrencyService.PrimaryCurrency.CurrencyCode != "IRR")
                    throw new ErpIntegrationException("erp_contract_price_store_or_currency_invalid");
                var tax = await Services.SettingFactory.LoadSettingsAsync<TaxSettings>(model.StoreId.Value);
                if (model.IncludesTax != tax.PricesIncludeTax)
                    throw new ErpIntegrationException("catalog_tax_basis_mismatch");

                var after = ErpSettingsJson.Write(settings);
                if (before != after)
                {
                    connection.ProviderSettingsJson = after;
                    connection.ConfigurationVersion = Guid.NewGuid();
                }
                providers.Resolve<IErpProviderConfiguration>(connection.Provider).Validate(connection);

                if (route == null)
                {
                    route = new ErpOperationConfiguration { CompanyCode = connection.CompanyCode, Operation = ErpContractPriceSync.Operation };
                    db.Set<ErpOperationConfiguration>().Add(route);
                }
                route.ConnectionId = connection.Id;
                route.IntervalMinutes = model.IntervalMinutes;
                route.BatchSize = model.BatchSize;
                route.Enabled = route.ScheduleEnabled = true;
                route.NextOffset = 0;
                route.LastSucceededUtc = null;
                route.NextRunUtc = DateTime.UtcNow;
                route.Revision = Guid.NewGuid();
                router.Validate(route, connection);
            }
            else if (route != null)
            {
                // Turning off leaves the saved provider options and other operation routes intact.
                route.Enabled = route.ScheduleEnabled = false;
                route.NextRunUtc = null;
                route.NextOffset = 0;
                route.Revision = Guid.NewGuid();
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (ErpIntegrationException ex)
        {
            var message = T("Plugins.ERP.Errors." + ex.Code);
            NotifyError(message.IsResourceNotFound ? T("Plugins.ERP.Errors.Generic", ex.Code).ToString() : message.ToString());
            return RedirectToAction(nameof(Index), new { id = model.Id });
        }
        NotifySuccess(T("Plugins.ERP.ContractPricing.Saved"));
        return RedirectToAction(nameof(Index), new { id = model.Id });
    }

    private IQueryable<ErpOperationConfiguration> Routes(string company)
        => db.Set<ErpOperationConfiguration>().Where(x => x.CompanyCode == company && x.Operation == ErpContractPriceSync.Operation);
}
