namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// SQL identifiers are generated only from the fixed native EF model allowlist.
internal sealed record CaptureSourceTable(CaptureSourceKind Kind, string QualifiedName, string EfName, string KeyColumn);
