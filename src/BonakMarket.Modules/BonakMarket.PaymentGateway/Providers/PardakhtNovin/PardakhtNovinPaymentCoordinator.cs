using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Data;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>
/// Durable PNA initiation orchestration for a committed native order. Internal and deliberately
/// not registered for runtime use until the callback and settlement flow are ready.
/// </summary>
internal sealed class PardakhtNovinPaymentCoordinator(
    SmartDbContext db, IPaymentService payments, PardakhtNovinConfigurationService configurations,
    PardakhtNovinCredentialResolver credentials, PardakhtNovinClient client)
{
    private readonly OnlinePaymentCoordinator<string, string> _coordinator =
        new(db, payments, OnlinePaymentAdapters.PardakhtNovin(configurations, credentials, client));

    /// <summary>
    /// Starts at most one bank request per persisted attempt. Requires an independent clean scope
    /// and a trusted native placement snapshot, never a request DTO.
    /// </summary>
    internal async Task<PardakhtNovinStartResult> StartAsync(PardakhtNovinOrderSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var result = await _coordinator.StartAsync(snapshot?.ToOnline(), cancellationToken);
        var outcome = result.Outcome switch
        {
            OnlinePaymentStartOutcome.AwaitingPayment => PardakhtNovinStartOutcome.AwaitingPayment,
            OnlinePaymentStartOutcome.ExistingAttempt => PardakhtNovinStartOutcome.ExistingAttempt,
            OnlinePaymentStartOutcome.ReservationConflict => PardakhtNovinStartOutcome.ReservationConflict,
            OnlinePaymentStartOutcome.IdempotencyConflict => PardakhtNovinStartOutcome.IdempotencyConflict,
            OnlinePaymentStartOutcome.OrderNotPayable => PardakhtNovinStartOutcome.OrderNotPayable,
            OnlinePaymentStartOutcome.NotConfigured => PardakhtNovinStartOutcome.NotConfigured,
            OnlinePaymentStartOutcome.ProviderDisabled => PardakhtNovinStartOutcome.ProviderDisabled,
            _ => PardakhtNovinStartOutcome.RequiresReconciliation
        };
        return new(outcome, result.PaymentId, result.Status, result.Handoff?.Url);
    }

    /// <summary>
    /// Correlates a provisional callback and claims one bank confirmation. The store ID must
    /// be resolved by a trusted server entry point, never from a callback field. No payment
    /// success is inferred from browser data. Not exposed as a public endpoint in this phase.
    /// </summary>
    internal async Task<PardakhtNovinCallbackOutcome> ConfirmCallbackAsync(int trustedStoreId, Guid paymentId,
        string callbackToken, CancellationToken cancellationToken)
    {
        var outcome = await _coordinator.ConfirmCallbackAsync(trustedStoreId, paymentId, callbackToken, cancellationToken);
        return outcome switch
        {
            OnlinePaymentCallbackOutcome.InvalidCorrelation => PardakhtNovinCallbackOutcome.InvalidCorrelation,
            OnlinePaymentCallbackOutcome.NotReady => PardakhtNovinCallbackOutcome.NotReady,
            OnlinePaymentCallbackOutcome.AlreadyVerified => PardakhtNovinCallbackOutcome.AlreadyVerified,
            OnlinePaymentCallbackOutcome.ConfirmationObserved => PardakhtNovinCallbackOutcome.ConfirmationObserved,
            _ => PardakhtNovinCallbackOutcome.RequiresReconciliation
        };
    }
}
