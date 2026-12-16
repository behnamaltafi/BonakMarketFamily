using BonakMarket.Core.Search;

namespace BonakMarket.StorefrontApi.Search;

/// <summary>
/// Optional internal module extension for Storefront text matching. Not an HTTP
/// contract or authorization source. Return only a complete, bounded ID/rank set.
/// </summary>
public interface IStorefrontProductCandidateSource
{
    /// <summary>
    /// Resolve candidates for trusted store/language context and the existing field
    /// policy. Return null if disabled, unready, unsupported, incomplete or unavailable.
    /// Never return partial hits, product text or customer-specific information.
    /// </summary>
    Task<IReadOnlyList<StorefrontSearchCandidate>> TryReadAsync(string term, int storeId, int languageId,
        SearchMode mode, bool includeSku, bool includeDescription, CancellationToken ct);
}
