namespace BonakMarket.Search.Elasticsearch.Diagnostics;

/// <summary>Count of sampled observations for one fixed outcome.</summary>
public sealed record SearchAnalyticsOutcomeCount(string Code, long Count);
