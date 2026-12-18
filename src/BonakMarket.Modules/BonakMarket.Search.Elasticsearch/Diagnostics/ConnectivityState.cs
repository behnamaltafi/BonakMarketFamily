namespace BonakMarket.Search.Elasticsearch.Diagnostics;

// Connectivity alone must never authorize use of an index.
internal enum ConnectivityState
{
    Disabled,
    NotConfigured,
    Reachable,
    Unavailable
}
