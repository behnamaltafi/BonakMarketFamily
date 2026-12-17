using System.Collections.Generic;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Cursor advances only after every item has been acknowledged. ScanExhausted
// means the baseline scan is done, not that the generation is search-ready.
internal sealed record ProductIndexPageResult(int LastAcknowledgedProductId,
    int AcknowledgedDocuments, bool ScanExhausted, IReadOnlyList<BulkItemFailure> Failures);
