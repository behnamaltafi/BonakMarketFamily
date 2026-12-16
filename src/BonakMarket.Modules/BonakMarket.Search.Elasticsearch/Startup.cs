using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Engine;
using BonakMarket.Engine.Builders;
using BonakMarket.Search.Elasticsearch.Diagnostics;
using BonakMarket.Search.Elasticsearch.Services;

namespace BonakMarket.Search.Elasticsearch;

internal sealed class Startup : StarterBase
{
    public override void ConfigureServices(IServiceCollection services, IApplicationContext appContext)
    {
        services.AddSingleton<ElasticsearchConnection>();
        services.AddScoped<ElasticsearchConnectivityProbe>();
    }
}
