using Autofac;
using System;
using System.Diagnostics;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Configuration;
using BonakMarket.Engine;
using BonakMarket.Scheduling;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

namespace BonakMarket.Search.Elasticsearch.Tasks;

// Native scheduling is opt-in; it never creates or publishes a generation.
internal sealed class SearchIndexBuildTask(ISettingFactory settings, ILifetimeScopeAccessor scopeAccessor) : ITask
{
    private const int MaxIncrementalBatchesPerTick = 3;
    private const int MaxCapturePagesPerTick = 8;
    private static readonly TimeSpan CaptureSlot = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MinimumCapturePageBudget = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan IncrementalSlot = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan MinimumAdditionalBatchBudget = TimeSpan.FromSeconds(40);

    public ILogger Logger { get; set; } = NullLogger.Instance;

    public async Task Run(TaskExecutionContext ctx, CancellationToken cancelToken = default)
    {
        var policy = await settings.LoadSettingsAsync<ElasticsearchSearchSettings>(0);
        if (!policy.BuildProcessingEnabled && !policy.IncrementalProcessingEnabled)
            return;
        // The scheduler virtualizes a request customer/store and may track entities.
        // Use a separate native lifetime scope for the clean indexing unit of work.
        // Give retained updates the first bounded slot on every tick; a
        // successful baseline page must not starve the incremental worker.
        if (policy.IncrementalProcessingEnabled)
        {
            // Keep the original incremental time slot. Fast batches can make
            // additional progress, but never parallelize external version claims.
            long started = Stopwatch.GetTimestamp();
            if (policy.ChangeCaptureEnabled)
                await CaptureAsync(cancelToken);
            bool reconcile = policy.ReconciliationEnabled && SearchReconciliationSchedule.IsValid(
                policy.ReconciliationIntervalHours, policy.ReconciliationMaxEvidenceAgeHours);
            if (policy.ReconciliationEnabled && !reconcile)
                Logger.LogWarning("Reconciliation scheduling settings are invalid; processing dirty identities only.");

            for (int batch = 0; batch < MaxIncrementalBatchesPerTick; batch++)
            {
                cancelToken.ThrowIfCancellationRequested();
                var remaining = IncrementalSlot - Stopwatch.GetElapsedTime(started);
                if (remaining < MinimumAdditionalBatchBudget)
                    break;

                await using var scope = scopeAccessor.CreateLifetimeScope();
                bool more = await scope.Resolve<SearchIncrementalCoordinator>()
                    .RunNextBatchAsync(reconcile, policy.ReconciliationIntervalHours,
                        policy.ReconciliationMaxEvidenceAgeHours, remaining, cancelToken);
                if (!more)
                    break;
            }
        }

        if (policy.BuildProcessingEnabled)
        {
            await using var scope = scopeAccessor.CreateLifetimeScope();
            await scope.Resolve<SearchBuildCoordinator>().RunNextPageAsync(cancelToken);
        }
    }

    private async Task CaptureAsync(CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(CaptureSlot);
        long started = Stopwatch.GetTimestamp();
        try
        {
            for (int page = 0; page < MaxCapturePagesPerTick; page++)
            {
                budget.Token.ThrowIfCancellationRequested();
                if (CaptureSlot - Stopwatch.GetElapsedTime(started) < MinimumCapturePageBudget)
                    break;

                await using var scope = scopeAccessor.CreateLifetimeScope();
                bool more = await scope.Resolve<CaptureCoordinator>().RunAsync(budget.Token);
                if (!more)
                    break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Logger.LogWarning("Source capture exceeded its processing budget.");
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or InvalidOperationException or ArgumentException)
        {
            ct.ThrowIfCancellationRequested();
            // Keep native reconciliation available. The source coverage gate
            // independently blocks publication and customer routing.
            Logger.LogWarning("Source capture did not commit; verify the source coverage prerequisites.");
        }
    }

    internal static async Task EnsureRegisteredAsync(ITaskStore store)
    {
        await store.GetOrAddTaskAsync<SearchIndexBuildTask>(task =>
        {
            task.Name = "Elasticsearch index build";
            task.CronExpression = "*/1 * * * *";
            task.Enabled = false;
            task.StopOnError = false;
            task.RunPerMachine = false;
        });
    }
}
