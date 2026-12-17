using System;
using BonakMarket.Search.Elasticsearch.Diagnostics;
using BonakMarket.Search.Elasticsearch.Domain;

namespace BonakMarket.Search.Elasticsearch.Models;

/// <summary>Sanitized inactive-generation and scheduler status for administration.</summary>
public sealed class SearchAdminDashboardModel
{
    public SearchAdminSettingsModel Settings { get; set; }
    public bool TaskEnabled { get; set; }
    public DateTime? NextRunUtc { get; set; }
    public bool Configured { get; set; }
    public Guid? GenerationId { get; set; }
    public Guid? ActiveGenerationId { get; set; }
    public Guid? PreviousGenerationId { get; set; }
    public bool PublicationPending { get; set; }
    public Guid? PublicationOperationId { get; set; }
    public Guid? PublicationTargetGenerationId { get; set; }
    public bool PublicationDispatched { get; set; }
    public long SourceVersion { get; set; }
    public bool CanPublishGeneration { get; set; }
    public bool CanRollbackGeneration { get; set; }
    public bool CanResumeRetained { get; set; }
    public DateTime? LastCompletedSweepUtc { get; set; }
    public bool CanReplaceGeneration { get; set; }
    public bool CanChangeBuild { get; set; }
    public int RetainedCursor { get; set; }
    public int RetainedAttempt { get; set; }
    public DateTime? RetainedNextRetryUtc { get; set; }
    public SearchIndexBuildState? State { get; set; }
    public int LanguageCount { get; set; }
    public int LanguageOffset { get; set; }
    public int Cursor { get; set; }
    public int HighWater { get; set; }
    public long AcknowledgedDocuments { get; set; }
    public long PendingProducts { get; set; }
    public int Attempt { get; set; }
    public bool Paused { get; set; }
    public bool LeaseActive { get; set; }
    public string FailureCode { get; set; }
    public DateTime? UpdatedUtc { get; set; }
    public bool AnalyticsEnabled { get; set; }
    public SearchAnalyticsSummary[] Analytics { get; set; } = Array.Empty<SearchAnalyticsSummary>();
    public bool CanConfigure { get; set; }
    public bool CanOperate { get; set; }
}
