using System;

namespace BonakMarket.Search.Elasticsearch.Search;

// Provider-owned relevance policy v1. Larger scores are stronger matches.
// The values are exactly representable as Elasticsearch single-precision scores.
internal enum ProductMatchTier
{
    Description = 10,
    FuzzyName = 20,
    StemmedName = 30,
    SynonymName = 35,
    NameTokenPrefix = 40,
    NamePhrasePrefix = 50,
    WholeNamePrefix = 60,
    AllNameTokens = 70,
    NamePhrase = 80,
    ExactName = 90,
    ExactIdentifier = 100
}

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
