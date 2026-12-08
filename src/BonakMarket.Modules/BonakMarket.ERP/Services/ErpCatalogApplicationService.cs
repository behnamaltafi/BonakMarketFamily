using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Tax;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Stores;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Scheduled, explicitly opted-in application to already mapped native products.</summary>
public sealed class ErpCatalogApplicationService(SmartDbContext db, ErpProviderResolver providers, ICurrencyService currencies, ISettingFactory settings)
{
    internal async Task<int> RunPageAsync(ErpConnection c, string operation, int skip, int take, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null || db.ChangeTracker.HasChanges())
            throw new ErpIntegrationException("catalog_application_requires_independent_scope");
        if (skip < 0 || take is < 1 or > 100)
            throw new ErpIntegrationException("invalid_page_or_timeout");

        var provider = providers.Resolve<IErpCatalogApplicationProvider>(c.Provider);
        var policy = provider.GetApplicationSettings(c);
        var price = operation == "PublicPriceSync";
        var live = operation == "LiveStockSync";
        if (!price && !live && operation != "DraftStockSync")
            throw new ErpIntegrationException("unsupported_operation");
        if ((price && !policy.EnablePublicPriceSync) || (live && !policy.EnableLiveStockSync) ||
            (!price && !live && !policy.EnableDraftStockSync))
            throw new ErpIntegrationException("catalog_application_disabled");

        // The operation route is the effective administrator switch, including public price writes.
        // Do not fetch or apply any disabled, unscheduled or differently routed application.
        if (!await db.Set<ErpOperationConfiguration>().AsNoTracking().AnyAsync(x =>
            x.CompanyCode == c.CompanyCode && x.ConnectionId == c.Id && x.Operation == operation &&
            x.Enabled && x.ScheduleEnabled, ct))
            throw new ErpIntegrationException("catalog_application_disabled");

        await VerifyNativePolicyAsync(policy, price, ct);
        var now = DateTime.UtcNow;
        await db.Set<ErpSyncRun>().Where(x => x.ConnectionId == c.Id && x.Operation == operation && x.Status == "Running")
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, "Interrupted")
                .SetProperty(r => r.ErrorCode, "previous_execution_interrupted")
                .SetProperty(r => r.FinishedUtc, (DateTime?)now), ct);
        var run = new ErpSyncRun
        {
            ConnectionId = c.Id, Operation = operation, Status = "Running", StartedUtc = now,
            Offset = skip, CorrelationId = Guid.NewGuid()
        };
        db.Set<ErpSyncRun>().Add(run);
        await db.SaveChangesAsync(ct);

        var touched = new HashSet<int>();
        try
        {
            IReadOnlyList<ErpProduct> sourceProducts = Array.Empty<ErpProduct>();
            IReadOnlyList<ErpCatalogProduct> stockMappings = Array.Empty<ErpCatalogProduct>();
            IReadOnlyList<ErpStock> stocks = Array.Empty<ErpStock>();
            if (price)
            {
                sourceProducts = (await provider.GetProductsAsync(c, skip, take, ct)).Items;
                if (sourceProducts.Select(x => x.ExternalId).Distinct(StringComparer.Ordinal).Count() != sourceProducts.Count)
                    throw new ErpIntegrationException("duplicate_external_id");
            }
            else
            {
                stockMappings = await Mappings(c).OrderBy(x => x.Id).Skip(skip).Take(take).ToListAsync(ct);
                if (stockMappings.Count != 0)
                    stocks = await provider.GetStockForProductsAsync(c, stockMappings.Select(x => x.ExternalId).ToArray(),
                        policy.StockWarehouseId.Value, ct);
                if (stocks.Select(x => x.ProductExternalId).Distinct(StringComparer.Ordinal).Count() != stocks.Count)
                    throw new ErpIntegrationException("ambiguous_catalog_stock");
            }
            var count = price ? sourceProducts.Count : stockMappings.Count;
            var ids = price ? sourceProducts.Select(x => x.ExternalId).ToArray() : stockMappings.Select(x => x.ExternalId).ToArray();

            using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var mappings = await Mappings(c).Where(x => ids.Contains(x.ExternalId)).ToListAsync(ct);
            var nativeIds = mappings.Select(x => x.ProductId.Value).ToArray();

            // The scheduler may process several routes in the same scope. Do not reuse stale tracked products.
            foreach (var entry in db.ChangeTracker.Entries<Product>().Where(x => nativeIds.Contains(x.Entity.Id)).ToArray())
                entry.State = EntityState.Detached;

            var products = await db.Products.Where(x => nativeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            var variants = (await db.Set<ProductVariantAttribute>().AsNoTracking()
                .Where(x => nativeIds.Contains(x.ProductId)).Select(x => x.ProductId).Distinct().ToListAsync(ct)).ToHashSet();
            var combinations = (await db.Set<ProductVariantAttributeCombination>().AsNoTracking()
                .Where(x => nativeIds.Contains(x.ProductId)).Select(x => x.ProductId).Distinct().ToListAsync(ct)).ToHashSet();
            var orderedProducts = price || live ? new HashSet<int>() : (await db.Set<OrderItem>().AsNoTracking()
                .Where(x => nativeIds.Contains(x.ProductId)).Select(x => x.ProductId).Distinct().ToListAsync(ct)).ToHashSet();

            var sourceById = sourceProducts.ToDictionary(x => x.ExternalId, StringComparer.Ordinal);
            var stockById = stocks.ToDictionary(x => x.ProductExternalId, StringComparer.Ordinal);
            var initialMappingById = stockMappings.ToDictionary(x => x.ExternalId, StringComparer.Ordinal);
            foreach (var mapping in mappings)
            {
                if (!products.TryGetValue(mapping.ProductId.Value, out var product) ||
                    product.Deleted || product.IsSystemProduct || product.ProductType != ProductType.SimpleProduct ||
                    product.ParentGroupedProductId != 0 || product.IsDownload || product.IsRecurring ||
                    variants.Contains(product.Id) || combinations.Contains(product.Id))
                    continue;

                if (price)
                {
                    if (product.CustomerEntersPrice || product.CallForPrice || product.IsTaxExempt || product.IsGiftCard ||
                        !sourceById.TryGetValue(mapping.ExternalId, out var source))
                        continue;
                    var factor = ErpCatalogApplicationPolicy.UnitsPerSaleUnit(policy, source, product.QuantityUnitId);
                    var amount = factor.HasValue ? ErpCatalogApplicationPolicy.PublicPrice(source, factor.Value) : null;
                    if (amount.HasValue && amount.Value != product.Price)
                    {
                        touched.Add(product.Id);
                        product.Price = amount.Value;
                        product.UpdatedOnUtc = DateTime.UtcNow;
                    }
                }
                else
                {
                    // Drafts can be initialized only before order history exists. Published products
                    // may only be reduced, because the native checkout already decrements inventory.
                    if (product.IsGiftCard || product.ManageInventoryMethod != ManageInventoryMethod.ManageStock ||
                        product.LowStockActivity != LowStockActivity.Nothing ||
                        (live ? !product.Published || product.DisableBuyButton || product.BackorderMode != BackorderMode.NoBackorders
                            : product.Published || !product.DisableBuyButton || orderedProducts.Contains(product.Id)) ||
                        !mapping.ActiveForSale || mapping.LastSeenUtc < now.AddMinutes(-policy.MaxSnapshotAgeMinutes) ||
                        !initialMappingById.TryGetValue(mapping.ExternalId, out var before) ||
                        before.ProductId != mapping.ProductId || before.LastSeenUtc != mapping.LastSeenUtc ||
                        !stockById.TryGetValue(mapping.ExternalId, out var stock))
                        continue;

                    var source = ReadSnapshot(mapping);
                    var factor = ErpCatalogApplicationPolicy.UnitsPerSaleUnit(policy, source, product.QuantityUnitId);
                    var quantity = factor.HasValue
                        ? (live ? ErpCatalogApplicationPolicy.LiveStockCeiling(source, stock, factor.Value, product.StockQuantity)
                            : ErpCatalogApplicationPolicy.DraftStock(source, stock, factor.Value))
                        : null;
                    if (quantity.HasValue && quantity.Value != product.StockQuantity)
                    {
                        touched.Add(product.Id);
                        product.StockQuantity = quantity.Value;
                        product.UpdatedOnUtc = DateTime.UtcNow;
                    }
                }
            }

            // Native ProductHook handles stock and discount cache behavior; do not bulk UPDATE products.
            run.Status = "Succeeded";
            run.Rows = touched.Count;
            run.FinishedUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return count;
        }
        catch (Exception ex)
        {
            foreach (var entry in db.ChangeTracker.Entries<Product>().Where(x => touched.Contains(x.Entity.Id)).ToArray())
                entry.State = EntityState.Detached;
            db.Entry(run).State = EntityState.Detached;
            var cancelled = ex is OperationCanceledException && ct.IsCancellationRequested;
            var errorCode = ex is ErpIntegrationException erp ? erp.Code : cancelled ? "cancelled" : "catalog_application_failed";
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await db.Set<ErpSyncRun>().Where(x => x.Id == run.Id)
                    .ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, cancelled ? "Cancelled" : "Failed")
                        .SetProperty(r => r.ErrorCode, errorCode)
                        .SetProperty(r => r.FinishedUtc, (DateTime?)DateTime.UtcNow), cleanup.Token);
            }
            catch { /* The next page marks a stale Running record interrupted. */ }
            throw;
        }
    }

    private IQueryable<ErpCatalogProduct> Mappings(ErpConnection c) => db.Set<ErpCatalogProduct>().AsNoTracking()
        .Where(x => x.CompanyCode == c.CompanyCode && x.SourceCode == c.SourceCode && x.ProductId.HasValue);

    private async Task VerifyNativePolicyAsync(ErpCatalogApplicationSettings policy, bool price, CancellationToken ct)
    {
        var unitIds = policy.NativePackUnitId.HasValue
            ? new[] { policy.NativeSmallestUnitId.Value, policy.NativePackUnitId.Value }
            : new[] { policy.NativeSmallestUnitId.Value };
        if (await db.Set<QuantityUnit>().AsNoTracking().CountAsync(x => unitIds.Contains(x.Id), ct) != unitIds.Length)
            throw new ErpIntegrationException("catalog_native_unit_not_found");

        if (price)
        {
            var storeIds = await db.Set<Store>().AsNoTracking().Select(x => x.Id).Take(2).ToListAsync(ct);
            if (storeIds.Count != 1 || currencies.PrimaryCurrency.CurrencyCode != "IRR")
                throw new ErpIntegrationException("catalog_price_requires_single_irr_store");
            var tax = await settings.LoadSettingsAsync<TaxSettings>(storeIds[0]);
            if (policy.PublicPriceIncludesTax != tax.PricesIncludeTax)
                throw new ErpIntegrationException("catalog_tax_basis_mismatch");
        }
    }

    private static ErpProduct ReadSnapshot(ErpCatalogProduct mapping)
    {
        try
        {
            var snapshot = JsonSerializer.Deserialize<ErpProduct>(mapping.SnapshotJson);
            if (snapshot == null || snapshot.ExternalId != mapping.ExternalId)
                throw new JsonException();
            return snapshot;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentNullException)
        {
            throw new ErpIntegrationException("invalid_catalog_snapshot");
        }
    }
}
