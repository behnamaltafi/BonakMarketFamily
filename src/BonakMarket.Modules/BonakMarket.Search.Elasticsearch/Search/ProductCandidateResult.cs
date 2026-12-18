using System;
using System.Collections.Generic;

namespace BonakMarket.Search.Elasticsearch.Search;

internal sealed record ProductCandidateResult(ProductCandidateStatus Status, IReadOnlyList<ProductCandidateHit> Hits)
{
    internal static ProductCandidateResult Empty(ProductCandidateStatus status) =>
        new(status, Array.Empty<ProductCandidateHit>());
}
