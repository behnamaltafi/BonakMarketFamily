using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Reads local rate snapshots using only the trusted native calculation customer and store.</summary>
public sealed class ErpContractPriceReader(SmartDbContext db, ErpProviderResolver providers, ErpProtectedMetadata metadata)
{
    // Scoped to the native request/unit of work, not shared between customers or stores.
    private readonly Dictionary<(int StoreId, int CustomerId, int ProductId), PriceSource> _sources = new();
    private bool? _anyEnabled;

    internal async Task<bool> HasEnabledRouteAsync(CancellationToken ct)
    {
        _anyEnabled ??= await db.Set<ErpOperationConfiguration>().AsNoTracking()
            .AnyAsync(x => x.Operation == ErpContractPriceSync.Operation && x.Enabled && x.ScheduleEnabled, ct);
        return _anyEnabled.Value;
    }

    internal async Task<decimal?> GetAmountAsync(Product product, int customerId, int storeId, bool grossPrice,
        IReadOnlyList<int> batchProductIds, CancellationToken ct)
    {
        if (customerId <= 0 || storeId <= 0 || product.Id <= 0)
            return null;
        // Default-off installations do not scan customer/product mappings per listing.
        if (!await HasEnabledRouteAsync(ct))
            return null;
        if (_sources.Count >= 200)
            _sources.Clear();
        var key = (storeId, customerId, product.Id);
        if (!_sources.TryGetValue(key, out var source))
        {
            var ids = batchProductIds.Where(x => x > 0 && x != product.Id && !_sources.ContainsKey((storeId, customerId, x)))
                .Distinct().Take(19).Prepend(product.Id).ToArray();
            await LoadAsync(ids, customerId, storeId, ct);
            _sources.TryGetValue(key, out source);
        }

        if (source == null)
            return null;
        try
        {
            if (source.CompanyCode != source.Connection.CompanyCode || source.SourceCode != source.Connection.SourceCode ||
                source.CustomerCompanyCode != source.CompanyCode || source.CustomerSourceCode != source.SourceCode)
                return null;
            var provider = providers.Resolve<IErpContractPriceProvider>(source.Connection.Provider);
            var policy = provider.GetContractPricingSettings(source.Connection);
            if (!policy.Enabled || policy.StoreId != storeId || policy.IncludesTax != grossPrice)
                return null;
            var units = provider.GetApplicationSettings(source.Connection);
            var now = DateTime.UtcNow;
            var snapshot = metadata.Read<ErpContractPriceSnapshot>(ErpProtectedMetadata.PricesPurpose, source.MappingId, source.SnapshotJson);
            var catalog = JsonSerializer.Deserialize<ErpProduct>(source.CatalogJson);
            if (snapshot == null || catalog == null || !source.ActiveForSale || !catalog.ActiveForSale ||
                snapshot.MappingId != source.MappingId || snapshot.ProductId != product.Id ||
                snapshot.ExternalId != source.ExternalId || catalog.ExternalId != source.ExternalId ||
                snapshot.ConfigurationVersion != source.Connection.ConfigurationVersion ||
                snapshot.RouteRevision != source.RouteRevision ||
                snapshot.FetchedUtc > now || snapshot.FetchedUtc < now.AddMinutes(-policy.MaxAgeMinutes) ||
                source.LastSeenUtc > now ||
                source.LastSeenUtc < now.AddMinutes(-units.MaxSnapshotAgeMinutes))
                return null;
            var factor = ErpCatalogApplicationPolicy.UnitsPerSaleUnit(units, catalog, product.QuantityUnitId);
            return factor.HasValue
                ? ErpContractPricePolicy.Resolve(snapshot.Rates, source.ErpCustomerId,
                    ErpContractPricePolicy.BusinessDate(policy, now), factor.Value)
                : null;
        }
        catch (Exception ex) when (ex is ErpIntegrationException or JsonException or ArgumentNullException)
        {
            // Invalid or stale snapshots cannot supply a rate. Native fallback was explicitly
            // approved before enabling the policy. Never choose an arbitrary contract.
            return null;
        }
    }

    private async Task LoadAsync(int[] ids, int customerId, int storeId, CancellationToken ct)
    {
        var rows = await (from mapping in db.Set<ErpCatalogProduct>().AsNoTracking()
                          join route in db.Set<ErpOperationConfiguration>().AsNoTracking() on mapping.CompanyCode equals route.CompanyCode
                          join connection in db.Set<ErpConnection>().AsNoTracking() on route.ConnectionId equals connection.Id
                          join customer in db.Set<ErpCustomerMapping>().AsNoTracking()
                              on new { mapping.CompanyCode, mapping.SourceCode } equals new { customer.CompanyCode, customer.SourceCode }
                          join attribute in db.GenericAttributes.AsNoTracking() on mapping.Id equals attribute.EntityId
                          where mapping.ProductId.HasValue && ids.Contains(mapping.ProductId.Value) &&
                              route.Operation == ErpContractPriceSync.Operation && route.Enabled && route.ScheduleEnabled &&
                              connection.Enabled && connection.SourceCode == mapping.SourceCode &&
                              customer.CustomerId == customerId && customer.Status == ErpCustomerSyncStatus.Linked &&
                              customer.ErpCustomerId != null &&
                              attribute.KeyGroup == ErpContractPriceSync.KeyGroup && attribute.Key == ErpContractPriceSync.Key &&
                              attribute.StoreId == 0
                          select new PriceSource(mapping.Id, mapping.ProductId.Value, mapping.CompanyCode, mapping.SourceCode,
                              mapping.ExternalId, mapping.ActiveForSale, mapping.LastSeenUtc, mapping.SnapshotJson,
                              new ErpConnection { Id = connection.Id, CompanyCode = connection.CompanyCode, SourceCode = connection.SourceCode,
                                  Provider = connection.Provider, Enabled = connection.Enabled, ConfigurationVersion = connection.ConfigurationVersion,
                                  ProviderSettingsJson = connection.ProviderSettingsJson },
                              customer.CompanyCode, customer.SourceCode, customer.ErpCustomerId, route.Revision, attribute.Value)).ToListAsync(ct);
        foreach (var id in ids)
        {
            var matches = rows.Where(x => x.ProductId == id).Take(2).ToArray();
            _sources[(storeId, customerId, id)] = matches.Length == 1 ? matches[0] : null;
        }
    }

    private sealed record PriceSource(int MappingId, int ProductId, string CompanyCode, string SourceCode, string ExternalId,
        bool ActiveForSale, DateTime LastSeenUtc, string CatalogJson, ErpConnection Connection,
        string CustomerCompanyCode, string CustomerSourceCode, string ErpCustomerId, Guid RouteRevision, string SnapshotJson);
}
