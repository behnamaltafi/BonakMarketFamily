namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal enum PardakhtNovinStartOutcome
{
    AwaitingPayment,
    ExistingAttempt,
    ReservationConflict,
    IdempotencyConflict,
    OrderNotPayable,
    NotConfigured,
    ProviderDisabled,
    RequiresReconciliation
}
