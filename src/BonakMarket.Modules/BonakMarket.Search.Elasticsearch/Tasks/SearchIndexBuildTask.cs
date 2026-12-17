using Autofac;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Configuration;
using BonakMarket.Engine;
using BonakMarket.Scheduling;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

namespace BonakMarket.Search.Elasticsearch.Tasks;

// Native scheduling is opt-in; it never creates or publishes a generation.
internal sealed class SearchIndexBuildTask(ISettingFactory settings, ILifetimeScopeAccessor scopeAccessor) : ITask
{
    private const int MaxIncrementalBatchesPerTick = 3;
    private static readonly TimeSpan IncrementalSlot = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan MinimumAdditionalBatchBudget = TimeSpan.FromSeconds(40);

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
            for (int batch = 0; batch < MaxIncrementalBatchesPerTick; batch++)
            {
                cancelToken.ThrowIfCancellationRequested();
                var remaining = IncrementalSlot - Stopwatch.GetElapsedTime(started);
                if (remaining < MinimumAdditionalBatchBudget)
                    break;

                await using var scope = scopeAccessor.CreateLifetimeScope();
                bool more = await scope.Resolve<SearchIncrementalCoordinator>()
                    .RunNextBatchAsync(policy.ReconciliationEnabled, remaining, cancelToken);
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
