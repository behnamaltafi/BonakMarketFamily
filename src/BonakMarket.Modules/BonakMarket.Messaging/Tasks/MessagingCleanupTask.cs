using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Configuration;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Services;
using BonakMarket.Messaging.Monitoring;
using BonakMarket.Scheduling;

namespace BonakMarket.Messaging.Tasks;

/// <summary>Redacts terminal messaging content while retaining deduplication keys.</summary>
public sealed class MessagingCleanupTask(ISettingFactory settings, MessageRetentionService retention) : ITask
{
    public ILogger Logger { get; set; } = NullLogger.Instance;

    public async Task Run(TaskExecutionContext ctx, CancellationToken cancelToken = default)
    {
        var policy = await settings.LoadSettingsAsync<MessagingSettings>(0);
        var result = await retention.RunAsync(policy, cancelToken);
        MessagingMetrics.Retention(result.OutboxRedacted, result.InboxRedacted, result.HistoryDeleted);
        Logger.LogInformation("Messaging retention: outbox {Outbox}, inbox {Inbox}, history {History}",
            result.OutboxRedacted, result.InboxRedacted, result.HistoryDeleted);
        int deleted = await retention.CleanupSavedListHistoryAsync(policy, cancelToken);
        MessagingMetrics.NotificationRow("saved_list", "retention_deleted", deleted);
        Logger.LogInformation("Saved-list notification retention: {Count} rows", deleted);
    }

    internal static async Task EnsureRegisteredAsync(ITaskStore store)
    {
        var task = await store.GetOrAddTaskAsync<MessagingCleanupTask>(x =>
        {
            x.Name = "Messaging retention";
            x.CronExpression = "0 * * * *";
            x.Enabled = true;
            x.StopOnError = false;
            x.RunPerMachine = false;
        });
        if (task.Enabled && !task.NextRunUtc.HasValue)
            await store.CalculateFutureSchedulesAsync(new[] { task });
    }
}
