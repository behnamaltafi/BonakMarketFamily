namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

internal sealed record CaptureSourceChange(int RowId, long Version, string Operation, bool AffectsProjection = true);
