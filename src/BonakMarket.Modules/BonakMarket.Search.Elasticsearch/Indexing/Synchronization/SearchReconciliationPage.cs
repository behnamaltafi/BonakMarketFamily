namespace BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

// Empty page resets the keyset cursor; it is not proof that the generation is ready.
internal sealed record SearchReconciliationPage(int[] ProductIds, int NextCursor);
