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
}
