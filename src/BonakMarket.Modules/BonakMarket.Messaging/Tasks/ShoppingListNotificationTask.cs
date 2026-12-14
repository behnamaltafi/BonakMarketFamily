using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Messaging.Services;
using BonakMarket.Scheduling;

namespace BonakMarket.Messaging.Tasks;

/// <summary>Processes opted-in saved selections independently of order and direct stock delivery.</summary>
public sealed class ShoppingListNotificationTask(ShoppingListNotificationBatchProcessor processor) : ITask
{
    /// <inheritdoc/>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    /// <inheritdoc/>
    public async Task Run(TaskExecutionContext ctx, CancellationToken cancelToken = default)
    {
        int count = await processor.RunAsync(cancelToken);
        Logger.LogInformation("Saved-list notification dispositions: {Count}", count);
    }

    internal static async Task EnsureRegisteredAsync(ITaskStore store)
    {
        var task = await store.GetOrAddTaskAsync<ShoppingListNotificationTask>(x =>
        {
            x.Name = "Saved-list notifications";
            x.CronExpression = "*/30 * * * *";
            x.Enabled = true;
            x.StopOnError = false;
            x.RunPerMachine = false;
        });
        if (task.Enabled && !task.NextRunUtc.HasValue)
        {
            await store.CalculateFutureSchedulesAsync(new[] { task });
        }
    }
}
