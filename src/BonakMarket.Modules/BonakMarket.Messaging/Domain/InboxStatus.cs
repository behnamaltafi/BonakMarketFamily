namespace BonakMarket.Messaging.Domain;

public enum InboxStatus
{
    Received = 0,
    Processing = 1,
    RetryScheduled = 2,
    Processed = 3,
    DeadLetter = 4,
    Cancelled = 5,
    RequiresReview = 6
}
