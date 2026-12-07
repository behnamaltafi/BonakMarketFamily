namespace BonakMarket.PaymentGateway.Services;

internal enum OnlinePaymentStartOutcome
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
