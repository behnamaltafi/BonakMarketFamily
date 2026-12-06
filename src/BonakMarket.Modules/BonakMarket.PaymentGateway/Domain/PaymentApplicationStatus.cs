namespace BonakMarket.PaymentGateway.Domain;

/// <summary>Whether an independently verified payment has settled the native order.</summary>
public enum PaymentApplicationStatus
{
    NotApplied = 0,
    RequiresReview = 10,
    Applied = 20
}
