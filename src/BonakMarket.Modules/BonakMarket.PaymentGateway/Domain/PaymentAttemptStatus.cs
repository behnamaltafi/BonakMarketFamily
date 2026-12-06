namespace BonakMarket.PaymentGateway.Domain;

/// <summary>Outcome of a single bank payment intent, independent of order settlement.</summary>
public enum PaymentAttemptStatus
{
    Created = 10,
    Initiating = 20,
    AwaitingPayment = 30,
    Verifying = 40,
    Unknown = 50,
    Succeeded = 60,
    Failed = 70,
    Cancelled = 80,
    Expired = 90
}
