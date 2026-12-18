using System;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// Expected source lag is not an indexing failure and must not consume a retry.
internal sealed class ProjectionDeferredException() : Exception("The source capture boundary is not current.")
{
}
