using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Data;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.PaymentGateway.Services;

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
        => PardakhtNovinOrderSnapshot.FromOnline(await new OnlinePaymentPlacementResolver(db, evidence)
            .ResolveAsync(customerId, storeId, orderId, idempotencyKey, ct));

    internal static PardakhtNovinOrderSnapshot CreateSnapshot(Order order, CheckoutPlacementEvidence evidence,
        Guid idempotencyKey)
        => PardakhtNovinOrderSnapshot.FromOnline(OnlinePaymentPlacementResolver.CreateSnapshot(order, evidence, idempotencyKey));
}
