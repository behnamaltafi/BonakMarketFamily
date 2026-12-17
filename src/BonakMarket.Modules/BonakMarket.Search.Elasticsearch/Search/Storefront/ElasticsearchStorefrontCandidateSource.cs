using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Search;
using BonakMarket.StorefrontApi.Search;

namespace BonakMarket.Search.Elasticsearch.Search.Storefront;

// The optional integration edge lives here. Storefront does not reference this
// assembly or the Elastic client and continues to work without the module.
internal sealed class ElasticsearchStorefrontCandidateSource(SearchRoutingPolicyReader policy,
    IEnumerable<IActiveProductGenerationSelector> selectors, ProductCandidateReader reader,
    SearchCircuitBreaker circuit) : IStorefrontProductCandidateSource
{
    internal static readonly TimeSpan TotalBudget = TimeSpan.FromMilliseconds(750);

    public async Task<IReadOnlyList<StorefrontSearchCandidate>> TryReadAsync(string term, int storeId, int languageId,
        SearchMode mode, bool includeSku, bool includeDescription, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var available = selectors.Take(2).ToArray();
        if (available.Length != 1 || available[0] == null)
            return null;

        var request = new ProductCandidateRequest(term, languageId, mode, includeSku, includeDescription,
            IncludeOtherIdentifiers: false, Autocomplete: false, StoreId: storeId);
        if (storeId <= 0 || languageId <= 0 || ProductCandidateQuery.TryCreate(request) == null)
            return null;

        using var admission = circuit.TryEnter();
        if (admission == null)
            return null;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TotalBudget);
        try
        {
            if (!await policy.IsEnabledAsync(budget.Token))
                return null;

            var generation = await available[0].TrySelectAsync(languageId, budget.Token);
            ct.ThrowIfCancellationRequested();
            budget.Token.ThrowIfCancellationRequested();
            if (generation == null)
                return null;

            var result = await reader.ReadAsync(generation, request, budget.Token);
            ct.ThrowIfCancellationRequested();
            budget.Token.ThrowIfCancellationRequested();

            if (result.Status == ProductCandidateStatus.Unavailable)
            {
                admission.Complete(SearchCircuitOutcome.Failure);
                return null;
            }

            // Unsupported requests are neutral. Overflow and a valid empty set
            // are successful ES responses, but the native adapter still falls back.
            if (result.Status == ProductCandidateStatus.Unsupported)
                return null;

            if (result.Status == ProductCandidateStatus.Complete && result.Hits.Count != 0)
            {
                if (!await available[0].IsCurrentAsync(generation, budget.Token))
                    return null;
                ct.ThrowIfCancellationRequested();
                budget.Token.ThrowIfCancellationRequested();
                admission.Complete(SearchCircuitOutcome.Success);
                return result.Hits.Select(x => new StorefrontSearchCandidate(x.ProductId, (int)x.Score)).ToArray();
            }

            admission.Complete(SearchCircuitOutcome.Success);
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            admission.Complete(SearchCircuitOutcome.Failure);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or DbException or TimeoutException or
            InvalidOperationException or ArgumentException)
        {
            ct.ThrowIfCancellationRequested();
            admission.Complete(SearchCircuitOutcome.Failure);
            return null;
        }
    }
}
