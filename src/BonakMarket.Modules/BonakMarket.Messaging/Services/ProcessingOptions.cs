using BonakMarket.Messaging.Configuration;

namespace BonakMarket.Messaging.Services;

internal sealed record ProcessingOptions(
    bool OutboxEnabled, bool InboxEnabled, int OutboxBatchSize, int InboxBatchSize,
    int PollSeconds, int Concurrency, int LeaseSeconds, int TimeoutSeconds,
    bool AutomaticRetry, bool PartitionOrdering)
{
    internal const int LeaseSafetyMarginSeconds = 30;

    internal static ProcessingOptions From(MessagingSettings settings)
    {
        int timeout = Math.Clamp(settings.HandlerTimeoutSeconds, 1, 600);
        return new ProcessingOptions(settings.OutboxProcessingEnabled, settings.InboxProcessingEnabled,
            Math.Clamp(settings.OutboxBatchSize, 1, 1000), Math.Clamp(settings.InboxBatchSize, 1, 1000),
            Math.Clamp(settings.PollingIntervalSeconds, 1, 300),
            Math.Clamp(settings.MaxConcurrentHandlers, 1, 32),
            Math.Clamp(settings.LockDurationSeconds, timeout + LeaseSafetyMarginSeconds, 1800), timeout,
            settings.EnableAutomaticRetry, settings.EnablePartitionOrdering);
    }
}
