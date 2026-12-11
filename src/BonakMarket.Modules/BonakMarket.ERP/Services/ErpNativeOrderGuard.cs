using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Validates the native order, customer and product relationships before an explicit request-only submission.</summary>
public sealed class ErpNativeOrderGuard(SmartDbContext db, ErpProviderResolver providers)
{
    internal async Task ValidateAsync(ErpConnection connection, int orderId, int storeId, ErpOrderRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var expected = await BuildAsync(connection, orderId, storeId, request.OrderDate, ct);
        var supplied = ErpSalesEvidencePolicy.Aggregate(request.Lines.Select(x => new ErpOrderQuantity(x.ProductId, x.Quantity)));
        if (request.ReferenceKey != expected.ReferenceKey || request.CustomerId != expected.CustomerId ||
            !ErpSalesEvidencePolicy.Aggregate(expected.Lines.Select(x => new ErpOrderQuantity(x.ProductId, x.Quantity))).SequenceEqual(supplied))
            throw new ErpIntegrationException("native_order_quantity_mismatch");
    }

    // Derive only a request-only order; never reconstruct historical prices or payment amounts.
    internal async Task<ErpOrderRequest> BuildAsync(ErpConnection connection, int orderId, int storeId, DateOnly orderDate, CancellationToken ct)
    {
        if (orderId <= 0 || storeId <= 0)
            throw new ErpIntegrationException("invalid_native_order_scope");
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x => x.Id == orderId && x.StoreId == storeId, ct);
        if (order == null || order.Deleted || order.OrderGuid == Guid.Empty || order.OrderStatus == OrderStatus.Cancelled || order.PaymentStatus != PaymentStatus.Paid || order.RefundedAmount != 0 || !order.PaidDateUtc.HasValue)
            throw new ErpIntegrationException("native_order_not_eligible");

        var mappings = await db.Set<ErpCustomerMapping>().AsNoTracking().Where(x =>
            x.CustomerId == order.CustomerId && x.CompanyCode == connection.CompanyCode && x.SourceCode == connection.SourceCode &&
            x.Status == ErpCustomerSyncStatus.Linked).Take(2).ToListAsync(ct);
        if (mappings.Count != 1)
            throw new ErpIntegrationException("native_order_customer_mapping_mismatch");

        var items = await db.Set<OrderItem>().AsNoTracking().Where(x => x.OrderId == orderId)
            .OrderBy(x => x.Id).Take(101).ToListAsync(ct);
        if (items.Count is < 1 or > 100 || items.Any(x => x.Quantity <= 0 || !string.IsNullOrWhiteSpace(x.BundleData)))
            throw new ErpIntegrationException("native_order_items_not_supported");

        var ids = items.Select(x => x.ProductId).Distinct().ToArray();
        var products = await db.Products.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var linked = await db.Set<ErpCatalogProduct>().AsNoTracking().Where(x => x.ProductId.HasValue && ids.Contains(x.ProductId.Value) &&
            x.CompanyCode == connection.CompanyCode && x.SourceCode == connection.SourceCode).ToDictionaryAsync(x => x.ProductId.Value, ct);
        if (products.Count != ids.Length || linked.Count != ids.Length ||
            await db.Set<ProductVariantAttribute>().AsNoTracking().AnyAsync(x => ids.Contains(x.ProductId), ct) ||
            await db.Set<ProductVariantAttributeCombination>().AsNoTracking().AnyAsync(x => ids.Contains(x.ProductId), ct))
            throw new ErpIntegrationException("native_order_product_mapping_mismatch");

        var policy = providers.Resolve<IErpCatalogApplicationProvider>(connection.Provider).GetApplicationSettings(connection);
        ErpCatalogApplicationPolicy.ValidateUnitMapping(policy);
        if (policy.MaxSnapshotAgeMinutes is < 1 or > 10080)
            throw new ErpIntegrationException("invalid_catalog_application_settings");
        var now = DateTime.UtcNow;
        var expected = new List<ErpOrderQuantity>();
        foreach (var item in items)
        {
            var product = products[item.ProductId];
            var mapping = linked[item.ProductId];
            if (product.Deleted || product.IsSystemProduct || product.IsDownload || product.IsRecurring || product.IsGiftCard ||
                product.ProductType != ProductType.SimpleProduct || product.ParentGroupedProductId != 0 ||
                !string.IsNullOrWhiteSpace(item.AttributeDescription) || item.AttributeSelection.HasAttributes ||
                item.AttributeSelection.GetGiftCardInfo() != null || !mapping.ActiveForSale)
                throw new ErpIntegrationException("native_order_items_not_supported");

            if (mapping.LastSeenUtc > now || mapping.LastSeenUtc < now.AddMinutes(-policy.MaxSnapshotAgeMinutes))
                throw new ErpIntegrationException("native_order_catalog_snapshot_stale");

            ErpProduct source;
            try
            {
                source = JsonSerializer.Deserialize<ErpProduct>(mapping.SnapshotJson);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentNullException)
            {
                throw new ErpIntegrationException("invalid_catalog_snapshot");
            }
            if (source == null || source.ExternalId != mapping.ExternalId || !source.ActiveForSale)
                throw new ErpIntegrationException("invalid_catalog_snapshot");
            var factor = ErpCatalogApplicationPolicy.UnitsPerSaleUnit(policy, source, product.QuantityUnitId);
            if (!factor.HasValue)
                throw new ErpIntegrationException("catalog_unit_mapping_unverified");

            expected.Add(new(ParseId(mapping.ExternalId), checked(item.Quantity * factor.Value)));
        }

        var lines = ErpSalesEvidencePolicy.Aggregate(expected).Select(x => new ErpOrderLine(x.ProductId, x.Quantity)).ToArray();
        return new ErpOrderRequest(order.OrderGuid, "BM-" + order.Id.ToString(CultureInfo.InvariantCulture), orderDate,
            ParseId(mappings[0].ErpCustomerId), lines);
    }

    // Callers validate the pinned dispatch and native identifiers before rebuilding.
    internal async Task<(ErpOrderRequest Request, ErpSalesWriteEvidence Evidence)> RebuildEvidenceAsync(
        ErpConnection connection, ErpSalesWriteEvidence evidence, CancellationToken ct)
    {
        var request = await nativeOrders.BuildAsync(connection, evidence.LocalOrderId.Value, evidence.StoreId.Value,
            evidence.Dispatch.OrderDate, ct);
        var rebuilt = ErpSalesEvidencePolicy.Create(connection, "CreateOrder", request.ReferenceKey, request, request,
            evidence.LocalOrderId, evidence.StoreId);
        return (request, rebuilt);
    }

    private static int ParseId(string value)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id : throw new ErpIntegrationException("invalid_external_id");
}
