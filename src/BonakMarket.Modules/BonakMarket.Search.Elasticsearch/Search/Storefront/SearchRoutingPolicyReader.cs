using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;
using BonakMarket.Search.Elasticsearch.Configuration;

namespace BonakMarket.Search.Elasticsearch.Search.Storefront;

// Same global native Setting keys as SettingFactory. Read only these four
// booleans with cancellation, no cached fallback or independent settings store.
internal sealed class SearchRoutingPolicyReader(IDbContextFactory<SmartDbContext> contexts)
{
    private static readonly string[] RequiredKeys =
    {
        Key(nameof(ElasticsearchSearchSettings.Enabled)),
        Key(nameof(ElasticsearchSearchSettings.IncrementalProcessingEnabled)),
        Key(nameof(ElasticsearchSearchSettings.ChangeCaptureEnabled)),
        Key(nameof(ElasticsearchSearchSettings.ReconciliationEnabled))
    };

    internal async Task<bool> IsEnabledAsync(CancellationToken ct)
    {
        if (System.Transactions.Transaction.Current != null)
            return false;

        await using var db = await contexts.CreateDbContextAsync(ct);
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
            return false;

        var rows = await db.Set<Setting>().AsNoTracking().AsNoCaching()
            .Where(x => x.StoreId == 0 && RequiredKeys.Contains(x.Name))
            .Select(x => new { x.Name, x.Value })
            .Take(RequiredKeys.Length + 1).ToArrayAsync(ct);
        return rows.Length == RequiredKeys.Length &&
            RequiredKeys.All(key => rows.Count(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase) &&
                bool.TryParse(x.Value, out var enabled) && enabled) == 1);
    }

    private static string Key(string property) => nameof(ElasticsearchSearchSettings) + "." + property;
}
