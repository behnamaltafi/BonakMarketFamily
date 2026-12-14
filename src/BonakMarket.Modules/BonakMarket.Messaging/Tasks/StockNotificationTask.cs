using Microsoft.Extensions.Logging;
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
        int count = await processor.RunAsync(cancelToken);
        Logger.LogInformation("Stock notification dispositions: {Count}", count);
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
