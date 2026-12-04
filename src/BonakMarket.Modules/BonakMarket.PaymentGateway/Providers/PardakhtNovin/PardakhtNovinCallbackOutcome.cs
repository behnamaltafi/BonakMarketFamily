namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal enum PardakhtNovinCallbackOutcome
{
    InvalidCorrelation,
    NotReady,
    RequiresReconciliation,
    AlreadyVerified,
    ConfirmationObserved
}
