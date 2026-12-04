using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Data;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>
/// Prepares a trusted post-placement input for the existing coordinator. Never called
/// with an order total, provider, currency or customer supplied by a request body.
/// </summary>
internal sealed class PardakhtNovinPlacementResolver(
    SmartDbContext db, CheckoutPlacementEvidenceStore evidence)
{
    internal async Task<PardakhtNovinOrderSnapshot> ResolveAsync(int customerId, int storeId,
        int orderId, Guid idempotencyKey, CancellationToken ct)
    {
        if (customerId <= 0 || storeId <= 0 || orderId <= 0 || idempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("Owned order scope and idempotency key are required.");
        }

        var order = await db.Set<Order>().AsNoTracking().ApplyStandardFilter(customerId, storeId)
            .SingleOrDefaultAsync(x => x.Id == orderId && !x.Deleted, ct);
        if (order == null || order.PaymentMethodSystemName != PardakhtNovinProvider.SystemName)
        {
            return null;
        }

        var original = await evidence.ReadAsync(customerId, storeId, order.OrderGuid, ct);
        return CreateSnapshot(order, original, idempotencyKey);
    }

    internal static PardakhtNovinOrderSnapshot CreateSnapshot(Order order, CheckoutPlacementEvidence evidence,
        Guid idempotencyKey)
    {
        if (order == null || evidence == null || evidence.OrderGuid != order.OrderGuid ||
            evidence.CustomerId != order.CustomerId || evidence.StoreId != order.StoreId ||
            evidence.PaymentMethodSystemName != PardakhtNovinProvider.SystemName ||
            evidence.AcceptedTotal != order.OrderTotal)
        {
            return null;
        }

        var snapshot = new PardakhtNovinOrderSnapshot(order.Id, evidence.OrderGuid, evidence.CustomerId,
            evidence.StoreId, evidence.AcceptedTotal, evidence.BaseCurrencyCode, idempotencyKey);
        return PardakhtNovinAttemptPolicy.IsPayable(order, snapshot) ? snapshot : null;
    }
}
