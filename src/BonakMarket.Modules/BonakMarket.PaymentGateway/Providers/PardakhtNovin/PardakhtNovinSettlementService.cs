using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>
/// Applies independently verified money to the native order. Not registered or called by
/// the provisional PNA Confirm adapter; native side-effect and concurrent-writer gates remain.
/// </summary>
internal sealed class PardakhtNovinSettlementService(
    SmartDbContext db, IOrderProcessingService orders, ICurrencyService currencies, IOutboxPublisher outbox)
{
    internal async Task<PardakhtNovinSettlementOutcome> ApplyAsync(int trustedStoreId, Guid paymentId,
        CancellationToken cancellationToken)
    {
        var service = new OnlinePaymentSettlementService(db, orders, currencies, outbox);
        var outcome = await service.ApplyAsync(trustedStoreId, paymentId, PardakhtNovinProvider.SystemName, cancellationToken);
        return outcome switch
        {
            OnlinePaymentSettlementOutcome.Applied => PardakhtNovinSettlementOutcome.Applied,
            OnlinePaymentSettlementOutcome.AlreadyApplied => PardakhtNovinSettlementOutcome.AlreadyApplied,
            OnlinePaymentSettlementOutcome.NotVerified => PardakhtNovinSettlementOutcome.NotVerified,
            OnlinePaymentSettlementOutcome.RequiresReview => PardakhtNovinSettlementOutcome.RequiresReview,
            _ => PardakhtNovinSettlementOutcome.NotFound
        };
    }
}
