using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture;

internal sealed class SearchChangePublisher(SmartDbContext db, ISettingFactory settings,
    IConfiguration configuration, IOutboxPublisher outbox)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal async Task StageAsync(SmartDbContext sourceContext, IEnumerable<int> productIds, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var policy = await settings.LoadSettingsAsync<ElasticsearchSearchSettings>(0);
        if (!policy.ChangeCaptureEnabled)
            return;

        // Enqueue must use exactly the context whose business save is in progress.
        // Never publish from a different scope or perform an independent commit.
        if (!ReferenceEquals(db, sourceContext) || db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
            throw new InvalidOperationException("Search capture requires the native SQL Server save scope.");

        var indexNamespace = configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"];
        ProductIndexGeneration.ValidateNamespace(indexNamespace);
        foreach (var ids in productIds.Where(x => x > 0).Distinct().OrderBy(x => x)
            .Chunk(SearchProductsChangedMessage.MaxProducts))
        {
            ct.ThrowIfCancellationRequested();
            var message = new SearchProductsChangedMessage(indexNamespace, ids);
            outbox.Enqueue(new MessageEnvelope
            {
                MessageId = Guid.NewGuid(),
                MessageType = SearchProductsChangedMessage.MessageType,
                MessageVersion = SearchProductsChangedMessage.Version,
                Source = SearchProductsChangedMessage.Source,
                Payload = JsonSerializer.Serialize(message, JsonOptions)
            }, MessageDestinations.Local);
        }
    }
}
