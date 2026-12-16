using Autofac;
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
    public async Task Run(TaskExecutionContext ctx, CancellationToken cancelToken = default)
    {
        var policy = await settings.LoadSettingsAsync<ElasticsearchSearchSettings>(0);
        if (!policy.BuildProcessingEnabled && !policy.IncrementalProcessingEnabled)
            return;
        // The scheduler virtualizes a request customer/store and may track entities.
        // Use a separate native lifetime scope for the clean indexing unit of work.
        await using var scope = scopeAccessor.CreateLifetimeScope();
        if (policy.BuildProcessingEnabled &&
            await scope.Resolve<SearchBuildCoordinator>().RunNextPageAsync(cancelToken))
            return;

        if (policy.IncrementalProcessingEnabled)
            await scope.Resolve<SearchIncrementalCoordinator>().RunNextBatchAsync(policy.ReconciliationEnabled, cancelToken);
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
