namespace BonakMarket.StorefrontApi.Search;

/// <summary>A derived product identity and relative relevance rank, never an access grant.</summary>
/// <param name="ProductId">Positive native product identity.</param>
/// <param name="Rank">Positive integral relevance rank; larger ranks sort first.</param>
public sealed record StorefrontSearchCandidate(int ProductId, int Rank);
