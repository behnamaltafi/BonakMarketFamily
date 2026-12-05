using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Data;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Resolves the trusted online intent for the provider selected on a committed order.</summary>
internal sealed class OnlinePaymentPlacementResolver(SmartDbContext db, CheckoutPlacementEvidenceStore evidence)
{
    internal async Task<OnlinePaymentSnapshot> ResolveAsync(int customerId, int storeId,
        int orderId, Guid idempotencyKey, CancellationToken ct)
    {
        if (customerId <= 0 || storeId <= 0 || orderId <= 0 || idempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("Owned order scope and idempotency key are required.");
        }

        var order = await db.Set<Order>().AsNoTracking().ApplyStandardFilter(customerId, storeId)
            .SingleOrDefaultAsync(x => x.Id == orderId && !x.Deleted, ct);
        if (order == null || !OnlinePaymentPolicy.IsSupported(order.PaymentMethodSystemName))
        {
            return null;
        }

        var original = await evidence.ReadAsync(customerId, storeId, order.OrderGuid, ct);
        return CreateSnapshot(order, original, idempotencyKey);
    }

    internal static OnlinePaymentSnapshot CreateSnapshot(Order order, CheckoutPlacementEvidence evidence,
        Guid idempotencyKey)
    {
        if (order == null || evidence == null || evidence.OrderGuid != order.OrderGuid ||
            evidence.CustomerId != order.CustomerId || evidence.StoreId != order.StoreId ||
            evidence.PaymentMethodSystemName != order.PaymentMethodSystemName ||
            evidence.AcceptedTotal != order.OrderTotal)
        {
            return null;
        }

        var snapshot = new OnlinePaymentSnapshot(order.Id, evidence.OrderGuid, evidence.CustomerId,
            evidence.StoreId, evidence.AcceptedTotal, evidence.BaseCurrencyCode, idempotencyKey,
            evidence.PaymentMethodSystemName);
        return OnlinePaymentPolicy.IsPayable(order, snapshot) ? snapshot : null;
    }
}
