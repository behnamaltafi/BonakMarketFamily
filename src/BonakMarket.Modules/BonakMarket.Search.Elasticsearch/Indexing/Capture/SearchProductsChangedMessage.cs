namespace BonakMarket.Search.Elasticsearch.Indexing.Capture;

// Stable logical wire contract; derived work contains only tenant and product IDs.
internal sealed record SearchProductsChangedMessage(string IndexNamespace, int[] ProductIds)
{
    internal const string MessageType = "search.products-changed";
    internal const int Version = 1;
    internal const string Source = "BonakMarket.Search.Elasticsearch";
    internal const int MaxProducts = 100;
}
