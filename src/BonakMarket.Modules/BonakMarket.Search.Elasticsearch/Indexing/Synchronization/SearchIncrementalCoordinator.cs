using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

namespace BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

// Only catch up an inactive, fully scanned generation. Capture and reconciliation
// must be proven independently before any generation can become search-ready.
internal sealed class SearchIncrementalCoordinator(SearchBuildStore builds,
    SearchIncrementalStore work, ProductIndexPageRunner runner)
{
    internal async Task<bool> RunNextBatchAsync(CancellationToken ct)
    {
        var claim = await builds.TryClaimChangesAsync(ct);
        if (claim == null)
            return false;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            var captured = await work.ReadPendingAsync(claim, budget.Token);
            var languages = SearchBuildStore.ReadLanguageSnapshot(claim.Build);
            if (claim.Build.LanguageOffset != languages.Length)
                throw new InvalidOperationException("The baseline scan is not complete.");

            if (captured.Length != 0)
            {
                var ids = captured.Select(x => x.ProductId).ToArray();
                foreach (var languageId in languages)
                {
                    var result = await runner.ApplyClaimedChangesAsync(claim, languageId, ids, budget.Token);
                    if (!result.IsComplete(ids.Length))
                        throw new InvalidOperationException("An index change bulk item failed.");
                }
            }

            budget.Token.ThrowIfCancellationRequested();
            return await work.CompleteAsync(claim, captured, budget.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The next claim after expiration reserves a higher external version.
            throw;
        }
        catch
        {
            await builds.FailChangesAsync(claim, ct);
            throw new InvalidOperationException("The inactive index change batch failed.");
        }
    }
}
