using System;

namespace BonakMarket.Search.Elasticsearch.Configuration;

// Scheduling evidence from the same committed synchronization cohort.
// A completed sweep alone does not establish customer search readiness.
internal sealed record SearchReconciliationStatus(DateTime NextDueUtc, DateTime? CompletedUtc,
    DateTime? EvidenceExpiresUtc, bool RenewalWindowTooShort, bool AdvancedForRenewal);
