namespace BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

// The dirty revision captured before a source read. Later notifications remain pending.
internal sealed record DirtyProductRevision(int ProductId, long Revision);
