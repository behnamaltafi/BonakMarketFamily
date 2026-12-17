namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

internal sealed record CaptureSourceSnapshot(long CurrentVersion, long MinimumValidVersion, string Signature);
