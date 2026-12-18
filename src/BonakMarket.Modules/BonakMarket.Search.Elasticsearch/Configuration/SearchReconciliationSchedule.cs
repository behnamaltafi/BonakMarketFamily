using System;
using System.Collections.Generic;
using System.Linq;
using BonakMarket.Search.Elasticsearch.Domain;

namespace BonakMarket.Search.Elasticsearch.Configuration;

// Periodic scheduling and evidence validity are intentionally separate.
// The default evidence age preserves the existing conservative readiness bound.
internal static class SearchReconciliationSchedule
{
    internal const int DefaultIntervalHours = 1;
    internal const int DefaultMaxEvidenceAgeHours = 3;

    internal static bool IsValid(int intervalHours, int maxAgeHours) =>
        intervalHours is >= 1 and <= 168 &&
        maxAgeHours is >= 3 and <= 720 && maxAgeHours > intervalHours;

    // Only matching, acknowledged sweeps across the whole cohort can defer a new sweep.
    // Publication and capture-boundary changes override the periodic interval.
    internal static DateTime NextDueUtc(DateTime nowUtc, int intervalHours, long requiredVersion,
        int expectedCount, IReadOnlyCollection<SearchIndexGeneration> rows)
    {
        if (intervalHours is < 1 or > 168)
            throw new ArgumentOutOfRangeException(nameof(intervalHours));

        if (expectedCount <= 0 || rows.Count != expectedCount ||
            rows.Any(x => !x.BaselineComplete || !x.LastCompletedSweepStartVersion.HasValue ||
                x.LastCompletedSweepStartVersion.Value <= requiredVersion ||
                !x.LastCompletedSweepVersion.HasValue ||
                x.LastCompletedSweepVersion.Value < x.LastCompletedSweepStartVersion.Value ||
                x.LastCompletedSweepVersion.Value > x.LastAcknowledgedBatchVersion ||
                !x.LastCompletedSweepStartedOnUtc.HasValue || !x.LastSweepCompletedOnUtc.HasValue ||
                x.LastSweepCompletedOnUtc.Value < x.LastCompletedSweepStartedOnUtc.Value ||
                x.LastSweepCompletedOnUtc.Value > nowUtc) ||
            rows.Select(x => x.LastCompletedSweepStartVersion).Distinct().Count() != 1 ||
            rows.Select(x => x.LastCompletedSweepVersion).Distinct().Count() != 1)
            return nowUtc;

        return rows.Max(x => x.LastSweepCompletedOnUtc.Value).AddHours(intervalHours);
    }
}
