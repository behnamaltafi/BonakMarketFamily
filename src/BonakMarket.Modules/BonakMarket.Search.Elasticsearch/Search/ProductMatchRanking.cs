using System;

namespace BonakMarket.Search.Elasticsearch.Search;

internal static class ProductMatchRanking
{
    internal static bool IsValidScore(double score) =>
        double.IsFinite(score) && score >= (int)ProductMatchTier.Description &&
        score <= (int)ProductMatchTier.ExactIdentifier &&
        score == (int)score && Enum.IsDefined((ProductMatchTier)(int)score);

    internal static bool IsStrictlyOrdered(ProductCandidateHit previous, ProductCandidateHit current) =>
        previous.Score > current.Score ||
        (previous.Score == current.Score && previous.ProductId < current.ProductId);
}
