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

    // The native task runs once a minute by default. Allow one tick of headroom
    // in addition to the measured duration; this is an estimate, not an SLA.
    private static readonly TimeSpan SchedulerHeadroom = TimeSpan.FromMinutes(1);

    // Only matching, acknowledged sweeps across the whole cohort can defer a new sweep.
    // Publication and capture-boundary changes override the periodic interval.
    internal static SearchReconciliationStatus Evaluate(DateTime nowUtc, int intervalHours, int maxAgeHours,
        long requiredVersion, int expectedCount, IReadOnlyCollection<SearchIndexGeneration> rows)
    {
        if (!IsValid(intervalHours, maxAgeHours))
            throw new ArgumentException("Invalid reconciliation schedule.");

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
            return new SearchReconciliationStatus(nowUtc, null, null, false, false);

        // Use the widest observed span across targets. Evidence ages from
        // the start, not completion. Do not relax the independent readiness gate.
        DateTime started = rows.Min(x => x.LastCompletedSweepStartedOnUtc.Value);
        DateTime completed = rows.Max(x => x.LastSweepCompletedOnUtc.Value);
        DateTime expires = started.AddHours(maxAgeHours);
        DateTime periodicDue = completed.AddHours(intervalHours);
        DateTime renewalDue = expires - (completed - started) - SchedulerHeadroom;

        // If a second sweep cannot fit even with one idle tick, restarting
        // continuously cannot preserve readiness. Honor the configured interval
        // and let the existing SQL fallback operate; the dashboard warns.
        bool tooShort = renewalDue < completed + SchedulerHeadroom;
        bool advance = !tooShort && renewalDue < periodicDue;
        return new SearchReconciliationStatus(advance ? renewalDue : periodicDue,
            completed, expires, tooShort, advance);
    }
}
