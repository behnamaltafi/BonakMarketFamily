namespace BonakMarket.Messaging.Domain;

public enum OutboxStatus
{
    Pending = 0,
    Processing = 1,
    RetryScheduled = 2,
    Published = 3,
    DeadLetter = 4,
    Cancelled = 5,
    RequiresReview = 6
}
