namespace BonakMarket.Search.Elasticsearch.Diagnostics;

internal enum SearchAnalyticsOutcome
{
    Disabled,
    Unsupported,
    AdmissionRejected,
    NotReady,
    Candidates,
    EmptyCandidates,
    Overflow,
    Unavailable,
    Timeout,
    Cancelled,
    StaleEvidence,
    Unexpected
}
