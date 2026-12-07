namespace BonakMarket.PaymentGateway.Services;

internal enum OnlinePaymentCallbackOutcome
{
    InvalidCorrelation,
    NotReady,
    RequiresReconciliation,
    AlreadyVerified,
    ConfirmationObserved,
    UnsuccessfulBrowserReturn
}
