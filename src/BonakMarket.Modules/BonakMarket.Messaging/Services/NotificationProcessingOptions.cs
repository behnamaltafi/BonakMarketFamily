using BonakMarket.Messaging.Configuration;

namespace BonakMarket.Messaging.Services;

internal sealed record NotificationProcessingOptions(int StockBatchSize, int ListBatchSize, int PassSeconds,
    int DailyLimit, int CooldownHours)
{
    internal static NotificationProcessingOptions From(MessagingSettings settings) => new(
        Math.Clamp(settings.StockNotificationBatchSize, 1, 500),
        Math.Clamp(settings.ListNotificationBatchSize, 1, 200),
        Math.Clamp(settings.NotificationPassSeconds, 5, 120),
        Math.Clamp(settings.ListNotificationDailyLimit, 1, 100),
        Math.Clamp(settings.ListNotificationCooldownHours, 1, 24));
}
