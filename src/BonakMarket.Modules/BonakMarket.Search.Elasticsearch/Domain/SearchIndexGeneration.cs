using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Hooks;
using BonakMarket.Domain;

namespace BonakMarket.Search.Elasticsearch.Domain;

/// <summary>Provider-owned metadata and acknowledged synchronization checkpoints for a concrete generation.</summary>
[Table("SearchIndexGeneration")]
[Hookable(false)]
[Index(nameof(IndexNamespace), nameof(GenerationId), IsUnique = true, Name = "UX_SearchIndexGeneration_Identity")]
public sealed class SearchIndexGeneration : BaseEntity
{
    /// <summary>Isolated tenant namespace.</summary>
    [Required, MaxLength(40)]
    public string IndexNamespace { get; set; }

    /// <summary>Never-reused concrete generation identity.</summary>
    public Guid GenerationId { get; set; }

    /// <summary>Mapping schema version fixed at reservation.</summary>
    public int SchemaVersion { get; set; }

    /// <summary>Immutable published language snapshot for this generation.</summary>
    [Required, MaxLength(1024)]
    public string LanguageIdsJson { get; set; }

    /// <summary>Whether the coordinator acknowledged every baseline page.</summary>
    public bool BaselineComplete { get; set; }

    /// <summary>Latest acknowledged incremental batch version, not a catalog freshness guarantee.</summary>
    public long LastAcknowledgedBatchVersion { get; set; }

    /// <summary>Starting version of an observed reconciliation pass, if one is in progress.</summary>
    public long? SweepStartVersion { get; set; }

    /// <summary>Database-clock claim time at the start of an observed sweep.</summary>
    public DateTime? SweepStartedOnUtc { get; set; }

    /// <summary>Conservative earliest read boundary of the last fully observed sweep.</summary>
    public DateTime? LastCompletedSweepStartedOnUtc { get; set; }

    /// <summary>Starting version of the latest fully observed reconciliation pass.</summary>
    public long? LastCompletedSweepStartVersion { get; set; }

    /// <summary>Final acknowledged version of the latest fully observed reconciliation pass.</summary>
    public long? LastCompletedSweepVersion { get; set; }

    /// <summary>Time the latest fully observed reconciliation pass was acknowledged.</summary>
    public DateTime? LastSweepCompletedOnUtc { get; set; }

    /// <summary>Reservation time from the native coordinator.</summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>Last metadata update time.</summary>
    public DateTime UpdatedOnUtc { get; set; }

    /// <summary>Database-generated optimistic concurrency token.</summary>
    [Timestamp]
    public byte[] RowVersion { get; set; }
}
