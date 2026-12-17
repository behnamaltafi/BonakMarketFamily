namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// Member initialization permits relational composition of row-key filters.
internal sealed record CaptureReference
{
    public int RowId { get; init; }
    public int ProductId { get; init; }
}
