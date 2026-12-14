using BonakMarket.Messaging.Models;
using BonakMarket.Messaging.Tasks;
using BonakMarket.Scheduling;

namespace BonakMarket.Messaging.Services;

/// <summary>Reads the native persistent scheduler history, independently of hosted-worker health.</summary>
public sealed class NotificationTaskStatusReader(ITaskStore tasks)
{
    internal async Task<IReadOnlyList<NotificationTaskStatusModel>> ReadAsync(CancellationToken ct)
    {
        var result = new List<NotificationTaskStatusModel>(3);
        result.Add(await ReadAsync<StockNotificationTask>("DirectStock", ct));
        result.Add(await ReadAsync<ShoppingListNotificationTask>("SavedList", ct));
        result.Add(await ReadAsync<MessagingCleanupTask>("Cleanup", ct));
        return result;
    }

    private async Task<NotificationTaskStatusModel> ReadAsync<T>(string nameKey, CancellationToken ct) where T : ITask
    {
        ct.ThrowIfCancellationRequested();
        var task = await tasks.GetTaskByTypeAsync<T>();
        var last = task == null ? null : await tasks.GetLastExecutionInfoByTaskIdAsync(task.Id);
        return Describe(nameKey, task, last);
    }

    internal static NotificationTaskStatusModel Describe(string nameKey, TaskDescriptor task, TaskExecutionInfo last)
    {
        var state = task == null ? "missing" :
            last?.IsRunning == true ? "running" :
            !task.Enabled ? "disabled" :
            last == null ? "pending" :
            last.SucceededOnUtc.HasValue ? "succeeded" : "failed";
        return new(nameKey, state, last?.StartedOnUtc, last?.FinishedOnUtc, task?.NextRunUtc);
    }
}
