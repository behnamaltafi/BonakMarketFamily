namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Safe operational metadata only; never persist the remote error body or product text.
internal sealed record BulkItemFailure(string DocumentId, int Status);
