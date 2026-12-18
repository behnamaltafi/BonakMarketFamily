using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture;

internal sealed class SearchProductsChangedHandler(SearchWorkStore work, IConfiguration configuration)
    : IMessageHandler<SearchProductsChangedMessage>
{
    internal const string ConsumerName = "search.products-changed";

    public Task HandleAsync(SearchProductsChangedMessage message, MessageEnvelope envelope, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var indexNamespace = configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"];
        if (message == null || envelope == null ||
            envelope.MessageType != SearchProductsChangedMessage.MessageType ||
            envelope.MessageVersion != SearchProductsChangedMessage.Version ||
            envelope.Source != SearchProductsChangedMessage.Source ||
            envelope.StoreId != null || envelope.MessageId == Guid.Empty ||
            string.IsNullOrEmpty(indexNamespace) ||
            !string.Equals(message.IndexNamespace, indexNamespace, StringComparison.Ordinal) ||
            message.ProductIds == null || message.ProductIds.Length == 0 ||
            message.ProductIds.Length > SearchProductsChangedMessage.MaxProducts ||
            message.ProductIds.Any(x => x <= 0) ||
            message.ProductIds.Distinct().Count() != message.ProductIds.Length)
            throw new PermanentMessageException();

        // The existing InboxProcessor commits these local dirty rows and the inbox
        // acknowledgement together. Never call Elasticsearch or save here.
        return work.MarkDirtyAsync(message.ProductIds, ct);
    }
}
