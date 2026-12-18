using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

namespace BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

// Catch up retained generations independently of an unfinished baseline.
// Capture and reconciliation must be proven before any generation is search-ready.
internal sealed class SearchIncrementalCoordinator(SearchBuildStore builds,
    SearchIncrementalStore work, ProductIndexPageRunner runner, SearchReconciliationReader reconciliation,
    SearchGenerationStore generations, ProductIndexBulkWriter writer)
{
    // True means a non-terminal successful page; the native task may take
    // another bounded slot. False stops this tick (no claim, no progress or EOF).
    internal async Task<bool> RunNextBatchAsync(bool reconcile, int reconciliationIntervalHours,
        int reconciliationMaxEvidenceAgeHours, TimeSpan processingBudget, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(processingBudget, TimeSpan.Zero);
        long started = Stopwatch.GetTimestamp();
        var claim = await builds.TryClaimChangesAsync(reconcile, ct);
        if (claim == null)
            return false;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            // Claim time consumes the slot as well. The claim uses the caller
            // token: cancelling its SQL update locally can strand a lease.
            var remaining = processingBudget - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
                throw new TimeoutException("The index change slot was exhausted.");
            budget.CancelAfter(remaining);

            var captured = await work.ReadPendingAsync(claim, budget.Token);
            var languages = SearchBuildStore.ReadLanguageSnapshot(claim.Build);
            if (!claim.RetainedOnly && claim.Build.LanguageOffset != languages.Length)
                throw new InvalidOperationException("The baseline scan is not complete.");

            await generations.ValidateTargetsAsync(claim, budget.Token);

            // Process dirty and sweep IDs together so an overlap is written only once
            // per language with this strict external version. Both use the same lease.
            // Before a new sweep, make prior acknowledged baseline writes visible,
            // including tombstones and index-only identities.
            bool runSweep = reconcile && (claim.ReconciliationCursor > 0 ||
                (await generations.ReadSweepStatusAsync(claim, reconciliationIntervalHours,
                    reconciliationMaxEvidenceAgeHours, claim.Build.UpdatedOnUtc, budget.Token)).NextDueUtc <=
                    claim.Build.UpdatedOnUtc);

            if (runSweep && claim.ReconciliationCursor == 0)
                await RefreshTargetsAsync();

            var page = runSweep
                ? await reconciliation.ReadNextAsync(claim, budget.Token)
                : null;
            var ids = captured.Select(x => x.ProductId)
                .Concat(page?.ProductIds ?? Array.Empty<int>()).Distinct().OrderBy(x => x).ToArray();
            if (ids.Length != 0)
            {
                foreach (var languageId in languages)
                {
                    var result = await runner.ApplyClaimedChangesAsync(claim, languageId, ids, budget.Token);
                    if (!result.IsComplete(ids.Length))
                        throw new InvalidOperationException("An index change bulk item failed.");
                }

                // A successful bulk response alone is not search visibility.
                // Do not commit dirty acknowledgements or freshness evidence
                // until every required concrete index refresh succeeds.
                await RefreshTargetsAsync();
            }

            budget.Token.ThrowIfCancellationRequested();
            bool completed = await work.CompleteAsync(claim, captured, page, budget.Token);
            // End a sweep at its empty page rather than start a new one on the
            // same scheduler tick; for dirty-only mode stop on an empty batch.
            // An empty dirty-only acknowledgement still renews the existing batch
            // evidence while the next periodic sweep is not due.
            return completed && (runSweep ? page.ProductIds.Length != 0 : captured.Length != 0);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The next claim after expiration reserves a higher external version.
            throw;
        }
        catch (ProjectionDeferredException)
        {
            ct.ThrowIfCancellationRequested();
            await builds.DeferProjectionAsync(claim, ct);
            return false;
        }
        catch
        {
            await builds.FailChangesAsync(claim, ct);
            throw new InvalidOperationException("The index change batch failed.");
        }

        async Task RefreshTargetsAsync()
        {
            foreach (var generation in claim.SynchronizationTargets())
            {
                budget.Token.ThrowIfCancellationRequested();
                builds.EnsureClean();
                if (!await builds.IsOwnedAsync(claim, claim.Build.State, budget.Token))
                    throw new InvalidOperationException("The index change lease was lost.");
                await writer.RefreshAsync(generation, budget.Token);
            }
        }
    }
}
