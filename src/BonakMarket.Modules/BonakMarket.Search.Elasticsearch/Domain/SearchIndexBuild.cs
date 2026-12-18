using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Hooks;
using BonakMarket.Domain;

namespace BonakMarket.Search.Elasticsearch.Domain;

/// <summary>One durable coordinator per isolated tenant namespace; never a catalog data owner.</summary>
[Table("SearchIndexBuild")]
[Hookable(false)]
[Index(nameof(IndexNamespace), IsUnique = true, Name = "UX_SearchIndexBuild_Namespace")]
public sealed class SearchIndexBuild : BaseEntity
{
    /// <summary>Isolated tenant namespace.</summary>
    [Required, MaxLength(40)]
    public string IndexNamespace { get; set; }

    /// <summary>Identity of the inactive concrete index.</summary>
    public Guid GenerationId { get; set; }

    /// <summary>Last confirmed active alias generation, if published by the lifecycle.</summary>
    public Guid? ActiveGenerationId { get; set; }

    /// <summary>Last confirmed previous alias generation retained for rollback.</summary>
    public Guid? PreviousGenerationId { get; set; }

    /// <summary>Durable unresolved publication identity; never cleared by lease expiry.</summary>
    public Guid? PublicationOperationId { get; set; }

    /// <summary>Target of the unresolved publication, if one exists.</summary>
    public Guid? PublicationTargetGenerationId { get; set; }

    /// <summary>Time the unresolved publication intent was recorded.</summary>
    public DateTime? PublicationStartedOnUtc { get; set; }

    /// <summary>Database-clock dispatch fence; null means no alias mutation may have been sent.</summary>
    public DateTime? PublicationDispatchedOnUtc { get; set; }

    /// <summary>Version boundary after the latest confirmed role transition.</summary>
    public long PublicationEpochVersion { get; set; }

    /// <summary>Mapping version of the generation.</summary>
    public int SchemaVersion { get; set; }

    /// <summary>Current baseline lifecycle state.</summary>
    public SearchIndexBuildState State { get; set; }

    /// <summary>Upper product ID fixed when the baseline starts.</summary>
    public int HighWaterProductId { get; set; }

    /// <summary>Bounded snapshot of published language IDs.</summary>
    [Required, MaxLength(1024)]
    public string LanguageIdsJson { get; set; }

    /// <summary>Current position in the language snapshot.</summary>
    public int LanguageOffset { get; set; }

    /// <summary>Last acknowledged baseline product ID; after ScanComplete, the reconciliation keyset cursor.</summary>
    public int LastProductId { get; set; }

    /// <summary>Independent reconciliation cursor for retained generations during replacement.</summary>
    public int RetainedCursor { get; set; }

    /// <summary>Saturating retry counter for retained-generation synchronization.</summary>
    public int RetainedAttempt { get; set; }

    /// <summary>Database-clock backoff for retained synchronization, independent of baseline pause.</summary>
    public DateTime? RetainedNextRetryUtc { get; set; }

    /// <summary>Number of acknowledged baseline documents.</summary>
    public long AcknowledgedDocuments { get; set; }

    /// <summary>Monotonically increasing external version allocator.</summary>
    public long SourceVersion { get; set; }

    /// <summary>Current claim identity.</summary>
    public Guid? LeaseOwner { get; set; }

    /// <summary>Database-clock lease expiration.</summary>
    public DateTime? LeaseUntilUtc { get; set; }

    /// <summary>Attempts for the current page.</summary>
    public int Attempt { get; set; }

    /// <summary>Earliest retry time.</summary>
    public DateTime? NextRetryUtc { get; set; }

    /// <summary>Whether new work is paused.</summary>
    public bool Paused { get; set; }

    /// <summary>Sanitized operational failure code.</summary>
    [MaxLength(80)]
    public string FailureCode { get; set; }

    /// <summary>Creation time for diagnostics.</summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>Last coordinator update time.</summary>
    public DateTime UpdatedOnUtc { get; set; }

    /// <summary>Database-generated optimistic concurrency token.</summary>
    [Timestamp]
    public byte[] RowVersion { get; set; }
}
