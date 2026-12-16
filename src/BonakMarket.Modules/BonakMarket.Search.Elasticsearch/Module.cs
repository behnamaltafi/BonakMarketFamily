using System.Threading.Tasks;
using BonakMarket.Engine.Modularity;
using BonakMarket.Search.Elasticsearch.Configuration;

namespace BonakMarket.Search.Elasticsearch;

internal sealed class Module : ModuleBase
{
    public override async Task InstallAsync(ModuleInstallationContext context)
    {
        await ImportLanguageResourcesAsync();
        await TrySaveSettingsAsync<ElasticsearchSearchSettings>();
        await base.InstallAsync(context);
    }
}
