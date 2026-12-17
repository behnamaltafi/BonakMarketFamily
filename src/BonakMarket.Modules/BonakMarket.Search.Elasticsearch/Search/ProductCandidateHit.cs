namespace BonakMarket.Search.Elasticsearch.Search;

// Never return index text, commercial values or ACL information to a caller.
internal sealed record ProductCandidateHit(int ProductId, double Score);
