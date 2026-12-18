using System;
using System.Linq;
using System.Globalization;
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

    // Read the same native settings inside the caller's readiness/publication snapshot.
    // Missing values on upgrade keep the conservative historical three-hour evidence bound.
    // Invalid or duplicate rows fail closed instead of silently widening that bound.
    internal static async Task<int?> ReadSweepMaxAgeHoursAsync(SmartDbContext db, CancellationToken ct)
    {
        string intervalKey = Key(nameof(ElasticsearchSearchSettings.ReconciliationIntervalHours));
        string ageKey = Key(nameof(ElasticsearchSearchSettings.ReconciliationMaxEvidenceAgeHours));
        var rows = await db.Set<Setting>().AsNoTracking().AsNoCaching()
            .Where(x => x.StoreId == 0 && (x.Name == intervalKey || x.Name == ageKey))
            .Select(x => new { x.Name, x.Value }).Take(3).ToArrayAsync(ct);
        int? interval = Read(intervalKey, SearchReconciliationSchedule.DefaultIntervalHours);
        int? age = Read(ageKey, SearchReconciliationSchedule.DefaultMaxEvidenceAgeHours);
        return interval.HasValue && age.HasValue && SearchReconciliationSchedule.IsValid(interval.Value, age.Value)
            ? age : null;

        int? Read(string key, int fallback)
        {
            var values = rows.Where(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (values.Length == 0)
                return fallback;
            return values.Length == 1 &&
                int.TryParse(values[0].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result)
                ? result : null;
        }
    }

    private static string Key(string property) => nameof(ElasticsearchSearchSettings) + "." + property;
}
