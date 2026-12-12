using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.Scheduling;

namespace BonakMarket.PaymentGateway.Tasks;

/// <summary>Native scheduled monitoring of unresolved payments. Never sends a bank request.</summary>
public sealed class PaymentReconciliationTask(PaymentReconciliationQueries queries, ITaskStore tasks) : ITask
{
    public ILogger Logger { get; set; } = NullLogger.Instance;

    public async Task Run(TaskExecutionContext ctx, CancellationToken cancelToken = default)
    {
        // Register the separate disabled recovery schedule on existing installations.
        await PaymentRecoveryTask.EnsureRegisteredAsync(tasks);
        // All stores in this tenant. Do not rely on the scheduler's virtualized store.
        var count = await queries.Candidates(null, DateTime.UtcNow).CountAsync(cancelToken);
        if (count > 0)
        {
            Logger.LogWarning("Payment reconciliation requires operator review: {Count} unresolved attempts.", count);
        }
    }

    internal static async Task EnsureRegisteredAsync(ITaskStore store)
    {
        var task = await store.GetOrAddTaskAsync<PaymentReconciliationTask>(x =>
        {
            x.Name = "Payment reconciliation monitoring";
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
