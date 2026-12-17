using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Caching;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

namespace BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

internal sealed class SearchIncrementalStore(SmartDbContext db, SearchBuildStore builds,
    SearchGenerationStore generations)
{
    // Bound fan-out across the maximum 32 languages and preserve the lease budget.
    internal const int BatchSize = 25;

    internal async Task<DirtyProductRevision[]> ReadPendingAsync(BuildClaim claim, CancellationToken ct)
    {
        builds.EnsureClean();
        if (!await builds.IsOwnedAsync(claim, claim.Build.State, ct))
            throw new InvalidOperationException("The index change lease was lost.");

        return await db.Set<SearchIndexWork>().AsNoTracking().AsNoCaching()
            .Where(x => x.IndexNamespace == claim.Build.IndexNamespace && x.Revision > x.ProcessedRevision)
            .OrderBy(x => x.ChangedOnUtc).ThenBy(x => x.Id)
            .Take(BatchSize)
            .Select(x => new DirtyProductRevision(x.ProductId, x.Revision))
            .ToArrayAsync(ct);
    }

    internal async Task<bool> CompleteAsync(BuildClaim claim, IReadOnlyList<DirtyProductRevision> captured,
        SearchReconciliationPage page, CancellationToken ct)
    {
        builds.EnsureClean();
        if (captured.Count > BatchSize || captured.Any(x => x.ProductId <= 0 || x.Revision <= 0) ||
            captured.Select(x => x.ProductId).Distinct().Count() != captured.Count)
            throw new ArgumentException("Invalid dirty product batch.", nameof(captured));
        if (page != null && (page.ProductIds.Length > SearchReconciliationReader.BatchSize ||
            page.ProductIds.Any(x => x <= claim.ReconciliationCursor) ||
            !page.ProductIds.SequenceEqual(page.ProductIds.Distinct().OrderBy(x => x)) ||
            page.NextCursor != (page.ProductIds.Length == 0 ? 0 : page.ProductIds[^1])))
            throw new ArgumentException("Invalid reconciliation page.", nameof(page));

        // Revision acknowledgement and lease release commit together. No Elasticsearch
        // call is made inside this transaction. A newer notification is not acknowledged.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (!await builds.IsOwnedAsync(claim, claim.Build.State, ct))
                return false;

            var languages = SearchBuildStore.ReadLanguageSnapshot(claim.Build);
            var published = await db.Set<Language>().AsNoTracking().AsNoCaching().Where(x => x.Published)
                .OrderBy(x => x.Id).Select(x => x.Id).Take(languages.Length + 1).ToArrayAsync(ct);
            if (!published.SequenceEqual(languages))
                throw new InvalidOperationException("The index language set changed.");

            if (captured.Count != 0)
            {
                var ids = captured.Select(x => x.ProductId).ToArray();
                var rows = await db.Set<SearchIndexWork>().AsNoCaching()
                    .Where(x => x.IndexNamespace == claim.Build.IndexNamespace && ids.Contains(x.ProductId))
                    .ToListAsync(ct);
                var byId = rows.ToDictionary(x => x.ProductId);

                foreach (var item in captured)
                {
                    if (!byId.TryGetValue(item.ProductId, out var row) || row.Revision < item.Revision ||
                        row.ProcessedRevision >= item.Revision)
                        throw new InvalidOperationException("The dirty product revision is invalid.");

                    row.ProcessedRevision = item.Revision;
                }
            }

            await generations.StageBatchAsync(claim, page != null, page?.ProductIds.Length == 0, ct);
            await db.SaveChangesAsync(ct);

            // Recheck the database-clock lease after the revision writes; a lost lease
            // rolls back all acknowledgements, including the previous SaveChanges.
            int nextCursor = page?.NextCursor ?? claim.ReconciliationCursor;
            var owned = builds.Owned(claim, claim.Build.State);
            int changed = claim.RetainedOnly
                ? await owned.ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.RetainedCursor, nextCursor)
                    .SetProperty(x => x.RetainedAttempt, 0)
                    .SetProperty(x => x.RetainedNextRetryUtc, (DateTime?)null)
                    .SetProperty(x => x.LeaseOwner, (Guid?)null)
                    .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                    .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct)
                : await owned.ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.LastProductId, nextCursor)
                    .SetProperty(x => x.RetainedAttempt, 0)
                    .SetProperty(x => x.RetainedNextRetryUtc, (DateTime?)null)
                    .SetProperty(x => x.Attempt, 0)
                    .SetProperty(x => x.NextRetryUtc, (DateTime?)null)
                    .SetProperty(x => x.FailureCode, (string)null)
                    .SetProperty(x => x.LeaseOwner, (Guid?)null)
                    .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                    .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
            if (changed != 1)
                return false;

            await transaction.CommitAsync(ct);
            return true;
        }
        finally
        {
            // This is a dedicated scope. Clear acknowledged or rolled-back tracked
            // entities before any retry bookkeeping uses the same context.
            db.ChangeTracker.Clear();
        }
    }
}
