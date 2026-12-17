using System.Collections.Generic;

namespace BonakMarket.Search.Elasticsearch.Diagnostics;

/// <summary>Sampled, process-local aggregate; contains no terms or user identities.</summary>
public sealed record SearchAnalyticsSummary(string Channel, int SamplePercent, long Samples,
    int? P95UpperMilliseconds, bool P95AboveRange, IReadOnlyList<SearchAnalyticsOutcomeCount> Outcomes);

public sealed record SearchAnalyticsOutcomeCount(string Code, long Count);
