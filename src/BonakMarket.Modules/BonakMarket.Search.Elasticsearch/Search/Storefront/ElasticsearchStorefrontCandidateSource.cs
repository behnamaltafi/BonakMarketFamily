using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Search;
using BonakMarket.Search.Elasticsearch.Diagnostics;
using BonakMarket.StorefrontApi.Search;

namespace BonakMarket.Search.Elasticsearch.Search.Storefront;

// The optional integration edge lives here. Storefront does not reference this
// assembly or the Elastic client and continues to work without the module.
internal sealed class ElasticsearchStorefrontCandidateSource(SearchRoutingPolicyReader policy,
    IEnumerable<IActiveProductGenerationSelector> selectors, ProductCandidateReader reader,
    SearchCircuitBreaker circuit, SearchAnalytics analytics) : IStorefrontProductCandidateSource
{
    internal static readonly TimeSpan TotalBudget = TimeSpan.FromMilliseconds(750);

    public async Task<IReadOnlyList<StorefrontSearchCandidate>> TryReadAsync(string term, int storeId, int languageId,
        SearchMode mode, bool includeSku, bool includeDescription, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var observation = analytics.TryStart(SearchAnalyticsChannel.Storefront);
        IReadOnlyList<StorefrontSearchCandidate> Fallback(SearchAnalyticsOutcome outcome)
        {
            observation?.Complete(outcome);
            return null;
        }

        var available = selectors.Take(2).ToArray();
        if (available.Length != 1 || available[0] == null)
            return Fallback(SearchAnalyticsOutcome.Disabled);

        var request = new ProductCandidateRequest(term, languageId, mode, includeSku, includeDescription,
            IncludeOtherIdentifiers: false, Autocomplete: false, StoreId: storeId);
        if (storeId <= 0 || languageId <= 0 || ProductCandidateQuery.TryCreate(request) == null)
            return Fallback(SearchAnalyticsOutcome.Unsupported);

        using var admission = circuit.TryEnter();
        if (admission == null)
            return Fallback(SearchAnalyticsOutcome.AdmissionRejected);

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TotalBudget);
        try
        {
            if (!await policy.IsEnabledAsync(budget.Token))
                return Fallback(SearchAnalyticsOutcome.Disabled);

            var evidence = await available[0].TrySelectAsync(languageId, budget.Token);
            ct.ThrowIfCancellationRequested();
            budget.Token.ThrowIfCancellationRequested();
            if (evidence == null)
                return Fallback(SearchAnalyticsOutcome.NotReady);

            var result = await reader.ReadAsync(evidence.Generation, request, budget.Token);
            ct.ThrowIfCancellationRequested();
            budget.Token.ThrowIfCancellationRequested();

            if (result.Status == ProductCandidateStatus.Unavailable)
            {
                admission.Complete(SearchCircuitOutcome.Failure);
                return Fallback(SearchAnalyticsOutcome.Unavailable);
            }

            // Unsupported requests are neutral. Overflow and a valid empty set
            // are successful ES responses, but the native adapter still falls back.
            if (result.Status == ProductCandidateStatus.Unsupported)
                return Fallback(SearchAnalyticsOutcome.Unsupported);

            if (result.Status == ProductCandidateStatus.Complete && result.Hits.Count != 0)
            {
                if (!await available[0].IsCurrentAsync(evidence, budget.Token))
                    return Fallback(SearchAnalyticsOutcome.StaleEvidence);
                ct.ThrowIfCancellationRequested();
                budget.Token.ThrowIfCancellationRequested();
                admission.Complete(SearchCircuitOutcome.Success);
                var hits = result.Hits.Select(x => new StorefrontSearchCandidate(x.ProductId, (int)x.Score)).ToArray();
                observation?.Complete(SearchAnalyticsOutcome.Candidates);
                return hits;
            }

            admission.Complete(SearchCircuitOutcome.Success);
            return Fallback(result.Status == ProductCandidateStatus.Overflow ?
                SearchAnalyticsOutcome.Overflow : SearchAnalyticsOutcome.EmptyCandidates);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            admission.Complete(SearchCircuitOutcome.Failure);
            return Fallback(SearchAnalyticsOutcome.Timeout);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            observation?.Complete(SearchAnalyticsOutcome.Cancelled);
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or DbException or TimeoutException or
            InvalidOperationException or ArgumentException)
        {
            if (ct.IsCancellationRequested)
            {
                observation?.Complete(SearchAnalyticsOutcome.Cancelled);
                ct.ThrowIfCancellationRequested();
            }
            admission.Complete(SearchCircuitOutcome.Failure);
            return Fallback(ex is TimeoutException ? SearchAnalyticsOutcome.Timeout : SearchAnalyticsOutcome.Unavailable);
        }
    }
}
