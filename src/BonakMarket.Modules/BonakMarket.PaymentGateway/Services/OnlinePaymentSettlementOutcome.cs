namespace BonakMarket.PaymentGateway.Services;

internal enum OnlinePaymentSettlementOutcome
{
    NotFound,
    NotVerified,
    RequiresReview,
    AlreadyApplied,
    Applied
}
