using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

namespace BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

// A repeated keyset sweep over both sources covers identity-generated inserts,
// direct SQL writes, related data changes and products physically deleted from SQL.
internal sealed class SearchReconciliationReader(SmartDbContext db, SearchBuildStore builds,
    IndexedProductIdReader indexed)
{
    internal const int BatchSize = 50;

    internal async Task<SearchReconciliationPage> ReadNextAsync(BuildClaim claim, CancellationToken ct)
    {
        builds.EnsureClean();
        if (!await builds.IsOwnedAsync(claim, SearchIndexBuildState.ScanComplete, ct))
            throw new InvalidOperationException("The reconciliation lease was lost.");

        int cursor = claim.Build.LastProductId;
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        var sqlIds = await db.Set<Product>().AsNoTracking().AsNoCaching().ApplyStandardFilter()
            .Where(x => !x.Deleted && x.Id > cursor).OrderBy(x => x.Id)
            .Select(x => x.Id).Take(BatchSize).ToArrayAsync(ct);

        // No SQL transaction is open during the external enumeration.
        var indexIds = await indexed.ReadNextAsync(claim.Generation, cursor, BatchSize, ct);
        ct.ThrowIfCancellationRequested();
        if (!await builds.IsOwnedAsync(claim, SearchIndexBuildState.ScanComplete, ct))
            throw new InvalidOperationException("The reconciliation lease was lost.");

        // Each source returns its first N distinct ordered keys. The first N of
        // their union cannot skip a key visible in either source at read time.
        var ids = sqlIds.Concat(indexIds).Distinct().OrderBy(x => x).Take(BatchSize).ToArray();
        return new SearchReconciliationPage(ids, ids.Length == 0 ? 0 : ids[^1]);
    }
}
