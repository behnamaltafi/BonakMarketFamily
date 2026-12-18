using System;
using BonakMarket.Search.Elasticsearch.Diagnostics;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Web.Modelling;

namespace BonakMarket.Search.Elasticsearch.Models;

/// <summary>Sanitized inactive-generation and scheduler status for administration.</summary>
[LocalizedDisplay("Plugins.Search.Elasticsearch.Fields.")]
public sealed class SearchAdminDashboardModel
{
    /// <summary>Current global processing policy.</summary>
    [LocalizedDisplay("*Settings")]
    public SearchAdminSettingsModel Settings { get; set; }

    /// <summary>Whether deployment explicitly allows customer routing.</summary>
    [LocalizedDisplay("*CustomerRoutingAllowed")]
    public bool CustomerRoutingAllowed { get; set; }

    /// <summary>Whether the administrator enabled the optional customer candidate path.</summary>
    [LocalizedDisplay("*CustomerRoutingEnabled")]
    public bool CustomerRoutingEnabled { get; set; }

    /// <summary>Whether the native scheduled task is enabled.</summary>
    [LocalizedDisplay("*TaskEnabled")]
    public bool TaskEnabled { get; set; }

    /// <summary>Next scheduled invocation in UTC.</summary>
    [LocalizedDisplay("*NextRunUtc")]
    public DateTime? NextRunUtc { get; set; }

    /// <summary>Whether the provider namespace can be read.</summary>
    [LocalizedDisplay("*Configured")]
    public bool Configured { get; set; }

    /// <summary>Current coordinator generation identifier.</summary>
    [LocalizedDisplay("*GenerationId")]
    public Guid? GenerationId { get; set; }

    /// <summary>Last confirmed active alias target.</summary>
    [LocalizedDisplay("*ActiveGenerationId")]
    public Guid? ActiveGenerationId { get; set; }

    /// <summary>Last confirmed retained rollback target.</summary>
    [LocalizedDisplay("*PreviousGenerationId")]
    public Guid? PreviousGenerationId { get; set; }

    /// <summary>An unresolved publication blocks other lifecycle changes.</summary>
    [LocalizedDisplay("*PublicationPending")]
    public bool PublicationPending { get; set; }

    /// <summary>Identity of the durable publication intent.</summary>
    [LocalizedDisplay("*PublicationOperationId")]
    public Guid? PublicationOperationId { get; set; }

    /// <summary>Generation requested by the pending operation.</summary>
    [LocalizedDisplay("*PublicationTargetGenerationId")]
    public Guid? PublicationTargetGenerationId { get; set; }

    /// <summary>Indicates that an alias mutation may have been sent.</summary>
    [LocalizedDisplay("*PublicationDispatched")]
    public bool PublicationDispatched { get; set; }

    /// <summary>Monotonic source version allocated by the coordinator.</summary>
    [LocalizedDisplay("*SourceVersion")]
    public long SourceVersion { get; set; }

    /// <summary>Advisory eligibility; publication rechecks prerequisites.</summary>
    [LocalizedDisplay("*CanPublishGeneration")]
    public bool CanPublishGeneration { get; set; }

    /// <summary>Advisory eligibility; rollback rechecks prerequisites.</summary>
    [LocalizedDisplay("*CanRollbackGeneration")]
    public bool CanRollbackGeneration { get; set; }

    /// <summary>Whether an exhausted retained coordinator may resume.</summary>
    [LocalizedDisplay("*CanResumeRetained")]
    public bool CanResumeRetained { get; set; }

    /// <summary>Completion time, not a guarantee of source freshness.</summary>
    [LocalizedDisplay("*LastCompletedSweepUtc")]
    public DateTime? LastCompletedSweepUtc { get; set; }

    /// <summary>Whether the coordinator may reserve a replacement.</summary>
    [LocalizedDisplay("*CanReplaceGeneration")]
    public bool CanReplaceGeneration { get; set; }

    /// <summary>Whether inactive build controls are available.</summary>
    [LocalizedDisplay("*CanChangeBuild")]
    public bool CanChangeBuild { get; set; }

    /// <summary>Independent keyset cursor for retained versions.</summary>
    [LocalizedDisplay("*RetainedCursor")]
    public int RetainedCursor { get; set; }

    /// <summary>Current retry counter for retained synchronization.</summary>
    [LocalizedDisplay("*RetainedAttempt")]
    public int RetainedAttempt { get; set; }

    /// <summary>Earliest retry time for retained synchronization.</summary>
    [LocalizedDisplay("*RetainedNextRetryUtc")]
    public DateTime? RetainedNextRetryUtc { get; set; }

    /// <summary>Current baseline lifecycle state.</summary>
    [LocalizedDisplay("*State")]
    public SearchIndexBuildState? State { get; set; }

    /// <summary>Number of languages in the build snapshot.</summary>
    [LocalizedDisplay("*LanguageCount")]
    public int LanguageCount { get; set; }

    /// <summary>Position within the build language snapshot.</summary>
    [LocalizedDisplay("*LanguageOffset")]
    public int LanguageOffset { get; set; }

    /// <summary>Last acknowledged product key for the current pass.</summary>
    [LocalizedDisplay("*Cursor")]
    public int Cursor { get; set; }

    /// <summary>Upper product ID captured at baseline reservation.</summary>
    [LocalizedDisplay("*HighWater")]
    public int HighWater { get; set; }

    /// <summary>Estimated baseline key-space progress across the fixed language snapshot.</summary>
    public int? BaselineProgressPercent => State == SearchIndexBuildState.ScanComplete ? 100 :
        State == SearchIndexBuildState.Scanning && LanguageCount > 0
            ? Math.Clamp((int)(100d * (LanguageOffset + (HighWater > 0
                ? Math.Clamp((double)Cursor / HighWater, 0, 1) : 0)) / LanguageCount), 0, 99)
            : null;

    /// <summary>Whether synchronization addresses retained generations rather than the candidate.</summary>
    public bool IsRetainedSweep => ActiveGenerationId.HasValue &&
        (State != SearchIndexBuildState.ScanComplete || Paused);

    /// <summary>Acknowledged key for the current reconciliation cohort, never a product count.</summary>
    public int ReconciliationCursor => IsRetainedSweep ? RetainedCursor :
        State == SearchIndexBuildState.ScanComplete ? Cursor : 0;

    /// <summary>Highest current SQL product key for an approximate reconciliation range.</summary>
    public int? ReconciliationHighWater { get; set; }

    /// <summary>Estimated SQL key-space coverage; only durable EOF proves completion.</summary>
    public int? ReconciliationProgressPercent => ReconciliationCursor > 0 && ReconciliationHighWater > 0
        ? Math.Clamp((int)(100d * ReconciliationCursor / ReconciliationHighWater.Value), 0, 99)
        : null;

    /// <summary>Start of the observed reconciliation for the displayed cohort.</summary>
    public DateTime? CurrentSweepStartedUtc { get; set; }

    /// <summary>Last acknowledged completed reconciliation for the displayed cohort.</summary>
    public DateTime? CurrentSweepCompletedUtc { get; set; }

    /// <summary>Advisory next sweep due time, based on committed evidence and the current policy.</summary>
    public DateTime? NextReconciliationUtc { get; set; }

    /// <summary>Earliest retry for the common coordinator.</summary>
    public DateTime? NextRetryUtc { get; set; }

    /// <summary>Number of acknowledged baseline documents.</summary>
    [LocalizedDisplay("*AcknowledgedDocuments")]
    public long AcknowledgedDocuments { get; set; }

    /// <summary>Number of dirty product identities awaiting acknowledgement.</summary>
    [LocalizedDisplay("*PendingProducts")]
    public long PendingProducts { get; set; }

    /// <summary>Current baseline or common synchronization attempt count.</summary>
    [LocalizedDisplay("*Attempt")]
    public int Attempt { get; set; }

    /// <summary>Whether new work is paused.</summary>
    [LocalizedDisplay("*Paused")]
    public bool Paused { get; set; }

    /// <summary>Whether a worker currently holds a processing lease.</summary>
    [LocalizedDisplay("*LeaseActive")]
    public bool LeaseActive { get; set; }

    /// <summary>Sanitized operational error category.</summary>
    [LocalizedDisplay("*FailureCode")]
    public string FailureCode { get; set; }

    /// <summary>Last coordinator update time in UTC.</summary>
    [LocalizedDisplay("*UpdatedUtc")]
    public DateTime? UpdatedUtc { get; set; }

    /// <summary>Whether process-local sampled analytics are enabled.</summary>
    [LocalizedDisplay("*AnalyticsEnabled")]
    public bool AnalyticsEnabled { get; set; }

    /// <summary>Bounded candidate-path and diagnostic summaries.</summary>
    [LocalizedDisplay("*Analytics")]
    public SearchAnalyticsSummary[] Analytics { get; set; } = Array.Empty<SearchAnalyticsSummary>();

    /// <summary>Whether the explicit source capture epoch is configured.</summary>
    [LocalizedDisplay("*SourceCaptureConfigured")]
    public bool SourceCaptureConfigured { get; set; }

    /// <summary>Whether the recorded owner map is initialized without a persisted fault.</summary>
    [LocalizedDisplay("*SourceCaptureInitialized")]
    public bool SourceCaptureInitialized { get; set; }

    /// <summary>Whether the recorded capture epoch established its projection fence.</summary>
    [LocalizedDisplay("*SourceProjectionFenced")]
    public bool SourceProjectionFenced { get; set; }

    /// <summary>Last recorded SQL change tracking version.</summary>
    [LocalizedDisplay("*SourceCapturedVersion")]
    public long? SourceCapturedVersion { get; set; }

    /// <summary>Fixed upper SQL source version for the open window.</summary>
    [LocalizedDisplay("*SourceCaptureWindowThroughVersion")]
    public long? SourceCaptureWindowThroughVersion { get; set; }

    /// <summary>Current source kind in the open window.</summary>
    [LocalizedDisplay("*SourceCaptureWindowKind")]
    public int? SourceCaptureWindowKind { get; set; }

    /// <summary>Last committed change version in the current source.</summary>
    [LocalizedDisplay("*SourceCaptureWindowCursorVersion")]
    public long? SourceCaptureWindowCursorVersion { get; set; }

    /// <summary>Last committed source key at the cursor version.</summary>
    [LocalizedDisplay("*SourceCaptureWindowCursorRowId")]
    public int? SourceCaptureWindowCursorRowId { get; set; }

    /// <summary>Whether no open or inconsistent capture cursor is recorded.</summary>
    [LocalizedDisplay("*SourceCaptureWindowClosed")]
    public bool SourceCaptureWindowClosed { get; set; }

    /// <summary>Sanitized persisted source capture failure code.</summary>
    [LocalizedDisplay("*SourceCaptureFailure")]
    public string SourceCaptureFailure { get; set; }

    /// <summary>Whether the current administrator may configure the provider.</summary>
    [LocalizedDisplay("*CanConfigure")]
    public bool CanConfigure { get; set; }

    /// <summary>Whether the current administrator may perform index operations.</summary>
    [LocalizedDisplay("*CanOperate")]
    public bool CanOperate { get; set; }
}
