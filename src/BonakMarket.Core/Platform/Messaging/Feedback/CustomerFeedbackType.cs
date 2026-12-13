namespace BonakMarket.Core.Messaging;

/// <summary>Stable categories of private customer feedback.</summary>
public enum CustomerFeedbackType
{
    Suggestion = 1,
    Complaint = 2,
    OrderIssue = 3,
    PaymentIssue = 4,
    DeliveryIssue = 5,
    General = 6
}
