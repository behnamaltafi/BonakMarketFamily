namespace BonakMarket.PaymentGateway.Domain;

/// <summary>Financial refund workflow, independent of the original payment attempt.</summary>
public enum PaymentRefundStatus
{
    Draft = 10,
    Submitting = 20,
    Pending = 30,
    Unknown = 40,
    Applied = 50,
    Rejected = 60,
    Cancelled = 70
}
