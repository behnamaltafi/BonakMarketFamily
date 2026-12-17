using System.Collections.Generic;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

internal sealed record BulkWriteResult(int Acknowledged, IReadOnlyList<BulkItemFailure> Failures)
{
    internal bool IsComplete(int expected) => Acknowledged == expected && Failures.Count == 0;
}
