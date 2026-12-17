using System;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

namespace BonakMarket.Search.Elasticsearch.Search;

// An immutable point-in-time fence for the optional candidate read. Generation
// identity alone is insufficient after rollback or concurrent indexing.
internal sealed record ActiveGenerationEvidence(ProductIndexGeneration Generation,
    long PublicationEpoch, long AcknowledgedBatchVersion, int LanguageId, Guid CoverageEpoch, long CapturedThroughVersion);
