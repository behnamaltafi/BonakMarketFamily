using BonakMarket.Search.Elasticsearch.Domain;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// If any page observed a version beyond U, a coalesced change may be deferred
// to the next window. Its mask relative to U may omit an earlier indexed change.
// Filter again only after a complete catch-up to the live boundary.
internal static class CaptureProductMaskPolicy
{
    internal static void RecordCompletedWindow(SearchCaptureCheckpoint checkpoint, long currentSourceVersion)
    {
        checkpoint.ProductColumnMaskSafe = CaptureWindow.IsClosed(checkpoint) &&
            checkpoint.CapturedThroughVersion == currentSourceVersion;
    }
}
