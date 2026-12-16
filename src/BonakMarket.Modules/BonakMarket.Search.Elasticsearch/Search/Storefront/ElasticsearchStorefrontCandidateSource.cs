using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Search;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.StorefrontApi.Search;

namespace BonakMarket.Search.Elasticsearch.Search.Storefront;

// The optional integration edge lives here. Storefront does not reference this
// assembly or the Elastic client and continues to work without the module.
internal sealed class ElasticsearchStorefrontCandidateSource(ISettingFactory settings,
    IEnumerable<IActiveProductGenerationSelector> selectors, ProductCandidateReader reader)
    : IStorefrontProductCandidateSource
{
    internal static readonly TimeSpan TotalBudget = TimeSpan.FromMilliseconds(750);

    public async Task<IReadOnlyList<StorefrontSearchCandidate>> TryReadAsync(string term, int storeId, int languageId,
        SearchMode mode, bool includeSku, bool includeDescription, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // No implementation is registered until alias/readiness gates are
        // completed. In particular, do not even load provider settings or
        // contact Elasticsearch when there is no published-generation selector.
        var available = selectors.Take(2).ToArray();
        if (available.Length != 1 || available[0] == null)
            return null;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TotalBudget);

        // The native settings loader has no cancellation overload. Await its
        // completion in this scope rather than abandoning I/O on a disposed
        // context. Never start provider work after the budget expires.
        var policy = await settings.LoadSettingsAsync<ElasticsearchSearchSettings>(0);
        ct.ThrowIfCancellationRequested();
        budget.Token.ThrowIfCancellationRequested();
        if (!policy.Enabled)
            return null;

        var generation = await available[0].TrySelectAsync(languageId, budget.Token);
        ct.ThrowIfCancellationRequested();
        budget.Token.ThrowIfCancellationRequested();
        if (generation == null)
            return null;

        // All three routes use the same candidate policy, including fuzzy
        // matching. Autocomplete limit/debounce remains in the native facade.
        var result = await reader.ReadAsync(generation, new ProductCandidateRequest(term, languageId,
            mode, includeSku, includeDescription, IncludeOtherIdentifiers: false, Autocomplete: false,
            StoreId: storeId), budget.Token);

        ct.ThrowIfCancellationRequested();
        budget.Token.ThrowIfCancellationRequested();
        return result.Status == ProductCandidateStatus.Complete
            ? result.Hits.Select(x => new StorefrontSearchCandidate(x.ProductId, (int)x.Score)).ToArray()
            : null;
    }
}
