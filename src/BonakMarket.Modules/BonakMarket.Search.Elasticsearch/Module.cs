using System.Threading.Tasks;
using BonakMarket.Engine.Modularity;
using BonakMarket.Core;
using BonakMarket.Scheduling;
using BonakMarket.Search.Elasticsearch.Tasks;
using BonakMarket.Search.Elasticsearch.Configuration;

namespace BonakMarket.Search.Elasticsearch;

internal sealed class Module : ModuleBase
{
    public override async Task InstallAsync(ModuleInstallationContext context)
    {
        await ImportLanguageResourcesAsync();
        await TrySaveSettingsAsync<ElasticsearchSearchSettings>();
        await SearchIndexBuildTask.EnsureRegisteredAsync(Services.Resolve<ITaskStore>());
        await base.InstallAsync(context);
    }

    public override async Task UninstallAsync()
    {
        await Services.Resolve<ITaskStore>().TryDeleteTaskAsync<SearchIndexBuildTask>();
        // Preserve durable state and external generations; no destructive cleanup.
        await base.UninstallAsync();
    }
}
