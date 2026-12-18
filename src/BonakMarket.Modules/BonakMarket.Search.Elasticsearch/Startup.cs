using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Engine;
using BonakMarket.Core.Data;
using BonakMarket.Data;
using BonakMarket.Search.Elasticsearch.Data;
using BonakMarket.Search.Elasticsearch.Indexing.Synchronization;
using BonakMarket.Search.Elasticsearch.Indexing.Capture;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Search.Elasticsearch.Search;
using BonakMarket.Search.Elasticsearch.Search.Synonyms;
using BonakMarket.Search.Elasticsearch.Search.Storefront;
using BonakMarket.Search.Elasticsearch.Admin;
using BonakMarket.StorefrontApi.Search;
using BonakMarket.Engine.Builders;
using BonakMarket.Search.Elasticsearch.Diagnostics;
using BonakMarket.Search.Elasticsearch.Services;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

namespace BonakMarket.Search.Elasticsearch;

internal sealed class Startup : StarterBase
{
    public override void ConfigureServices(IServiceCollection services, IApplicationContext appContext)
    {
        services.AddSingleton<ElasticsearchConnection>();
        services.AddScoped<ElasticsearchConnectivityProbe>();
        services.AddScoped<ProductIndexProjection>();
        services.AddScoped<ProductIndexProvisioner>();
        services.AddScoped<ProductIndexBulkWriter>();
        services.AddScoped<ProductIndexPageRunner>();
        services.AddScoped<SearchGenerationStore>();
        services.AddScoped<SearchBuildStore>();
        services.AddScoped<SearchBuildCoordinator>();
        services.AddScoped<ProductIndexAliasTransport>();
        services.AddScoped<SearchPublicationStore>();
        services.AddScoped<SearchPublicationCoordinator>();
        services.AddScoped<SearchWorkStore>();
        services.AddScoped<SearchIncrementalStore>();
        services.AddScoped<SearchIncrementalCoordinator>();
        services.AddScoped<SearchReconciliationReader>();
        services.AddScoped<IndexedProductIdReader>();
        services.AddScoped<ProductCandidateReader>();
        services.AddScoped<IStorefrontProductCandidateSource, ElasticsearchStorefrontCandidateSource>();
        services.AddSingleton<SearchCircuitBreaker>();
        services.AddSingleton<SearchAnalytics>();
        services.AddScoped<SearchRoutingPolicyReader>();
        services.AddScoped<ActiveGenerationReadiness>();
        services.AddScoped<ActiveProductGenerationSelector>();
        services.AddScoped<IActiveProductGenerationSelector>(sp => sp.GetRequiredService<ActiveProductGenerationSelector>());
        services.AddScoped<SynonymStore>();
        services.AddScoped<SearchAdminService>();
        services.AddScoped<SearchChangePublisher>();
        services.AddScoped<CaptureSourceReader>();
        services.AddScoped<CaptureReferenceReader>();
        services.AddScoped<CaptureCoordinator>();
        services.AddMessageHandler<SearchProductsChangedMessage, SearchProductsChangedHandler>(
            SearchProductsChangedMessage.MessageType, SearchProductsChangedMessage.Version,
            SearchProductsChangedHandler.ConsumerName);
        services.AddTransient<IDbContextConfigurationSource<SmartDbContext>, SearchModelConfigurer>();
    }
}
