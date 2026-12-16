using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Caching;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

namespace BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

// A local inbox handler can stage coalesced identities in its existing SQL transaction.
// No SaveChanges, external calls, message acknowledgement or independent retry here.
internal sealed class SearchWorkStore(SmartDbContext db, IConfiguration configuration)
{
    internal async Task MarkDirtyAsync(IReadOnlyList<int> productIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productIds.Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(productIds.Count, 500);
        if (productIds.Any(x => x <= 0))
            throw new ArgumentException("Invalid affected product identifier.", nameof(productIds));
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction == null || System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("Dirty index work requires the caller's explicit SQL transaction.");

        var indexNamespace = configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"];
        ProductIndexGeneration.ValidateNamespace(indexNamespace);
        var ids = productIds.Distinct().OrderBy(x => x).ToArray();
        var set = db.Set<SearchIndexWork>();
        var rows = await set.AsNoCaching().Where(x => x.IndexNamespace == indexNamespace && ids.Contains(x.ProductId)).ToListAsync(ct);
        var byId = rows.ToDictionary(x => x.ProductId);
        // Repeated calls within the same unit of work may see a not-yet-persisted insert.
        foreach (var row in set.Local.Where(x => x.IndexNamespace == indexNamespace && ids.Contains(x.ProductId)))
            byId[row.ProductId] = row;

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            if (byId.TryGetValue(id, out var row))
            {
                row.Revision = checked(row.Revision + 1);
                row.ChangedOnUtc = DateTime.UtcNow;
            }
            else
            {
                set.Add(new SearchIndexWork
                {
                    IndexNamespace = indexNamespace, ProductId = id,
                    Revision = 1, ProcessedRevision = 0, ChangedOnUtc = DateTime.UtcNow
                });
            }
        }
        // Unique key and rowversion make concurrent insert/update collisions fail the
        // caller transaction. The existing durable inbox is responsible for retry.
    }
}
