using System.Diagnostics;
using Microsoft.Extensions.Logging;
using BonakMarket.Messaging.Monitoring;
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
        var started = Stopwatch.StartNew();
        string outcome = "completed";
        try
        {
            int count = await processor.RunAsync(cancelToken);
            Logger.LogInformation("Notification task completed: {Count} dispositions", count);
        }
        catch (OperationCanceledException)
        {
            outcome = "cancelled";
            throw;
        }
        catch
        {
            outcome = "failed";
            throw;
        }
        finally
        {
            MessagingMetrics.NotificationPass("saved_list", outcome, started.Elapsed.TotalMilliseconds);
        }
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
