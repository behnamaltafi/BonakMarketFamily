namespace BonakMarket.Core.Messaging;

/// <summary>Persisted conversation state. An initial message is already waiting for staff.</summary>
public enum CustomerFeedbackStatus
{
    PendingAdmin = 1,
    PendingCustomer = 2,
    Closed = 3
}
