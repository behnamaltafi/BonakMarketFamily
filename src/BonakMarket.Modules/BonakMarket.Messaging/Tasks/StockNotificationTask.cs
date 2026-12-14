using System.Diagnostics;
using Microsoft.Extensions.Logging;
using BonakMarket.Messaging.Monitoring;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Messaging.Services;
using BonakMarket.Scheduling;

namespace BonakMarket.Messaging.Tasks;

/// <summary>Processes explicit stock notification requests in bounded native scheduler passes.</summary>
public sealed class StockNotificationTask(StockNotificationBatchProcessor processor) : ITask
{
    public ILogger Logger { get; set; } = NullLogger.Instance;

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
            MessagingMetrics.NotificationPass("direct_stock", outcome, started.Elapsed.TotalMilliseconds);
        }
    }

    internal static async Task EnsureRegisteredAsync(ITaskStore store)
    {
        var task = await store.GetOrAddTaskAsync<StockNotificationTask>(x =>
        {
            x.Name = "Stock notifications";
            x.CronExpression = "*/15 * * * *";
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
