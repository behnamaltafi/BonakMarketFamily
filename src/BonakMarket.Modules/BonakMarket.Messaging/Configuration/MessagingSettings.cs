using BonakMarket.Core.Configuration;

namespace BonakMarket.Messaging.Configuration;

/// <summary>Global operational settings for the durable messaging module.</summary>
public sealed class MessagingSettings : ISettings
{
    public bool OutboxProcessingEnabled { get; set; } = true;
    public bool InboxProcessingEnabled { get; set; } = true;
    public int OutboxBatchSize { get; set; } = 100;
    public int InboxBatchSize { get; set; } = 100;
    public int PollingIntervalSeconds { get; set; } = 5;
    public int MaxConcurrentHandlers { get; set; } = 4;
    public int LockDurationSeconds { get; set; } = 120;
    public int HandlerTimeoutSeconds { get; set; } = 60;
    public bool EnableAutomaticRetry { get; set; } = true;
    public bool EnablePartitionOrdering { get; set; }
    public bool CleanupEnabled { get; set; } = true;
    public int CompletedRetentionDays { get; set; } = 30;
    public int CancelledRetentionDays { get; set; } = 90;
    public int AttemptHistoryRetentionDays { get; set; } = 90;
    public int CleanupBatchSize { get; set; } = 100;
    /// <summary>Maximum direct stock subscriptions per scheduled pass.</summary>
    public int StockNotificationBatchSize { get; set; } = 200;
    /// <summary>Maximum saved selections per scheduled pass.</summary>
    public int ListNotificationBatchSize { get; set; } = 50;
    /// <summary>Cooperative admission budget in seconds for each notification pass.</summary>
    public int NotificationPassSeconds { get; set; } = 45;
    /// <summary>Maximum saved-list alerts per customer and store in a rolling day.</summary>
    public int ListNotificationDailyLimit { get; set; } = 10;
    /// <summary>Minimum interval between alerts of the same product and event family.</summary>
    public int ListNotificationCooldownHours { get; set; } = 6;
    /// <summary>Allows removal of old read saved-list history only; disabled by default.</summary>
    public bool ListNotificationCleanupEnabled { get; set; }
    /// <summary>Minimum age of both creation and read timestamps for saved-list cleanup.</summary>
    public int ListNotificationRetentionDays { get; set; } = 180;
}


