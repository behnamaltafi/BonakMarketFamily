using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;

namespace BonakMarket.Search.Elasticsearch.Configuration;

// Exact global native Setting rows; no alternate settings persistence.
// The caller owns its transaction and the duration of the snapshot.
internal static class SearchProcessingPolicy
{
    private static readonly string[] ProcessingKeys =
    [
        Key(nameof(ElasticsearchSearchSettings.IncrementalProcessingEnabled)),
        Key(nameof(ElasticsearchSearchSettings.ChangeCaptureEnabled)),
        Key(nameof(ElasticsearchSearchSettings.ReconciliationEnabled))
    ];

    private static readonly string[] LiveKeys =
        [.. ProcessingKeys, Key(nameof(ElasticsearchSearchSettings.Enabled))];

    internal static async Task<bool> IsEnabledAsync(SmartDbContext db, bool requireLive, CancellationToken ct)
    {
        var keys = requireLive ? LiveKeys : ProcessingKeys;
        var rows = await db.Set<Setting>().AsNoTracking().AsNoCaching()
            .Where(x => x.StoreId == 0 && keys.Contains(x.Name))
            .Select(x => new { x.Name, x.Value })
            .Take(keys.Length + 1).ToArrayAsync(ct);

        return rows.Length == keys.Length &&
            keys.All(key => rows.Count(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase) &&
                bool.TryParse(x.Value, out var enabled) && enabled) == 1);
    }

    private static string Key(string property) => nameof(ElasticsearchSearchSettings) + "." + property;
}
