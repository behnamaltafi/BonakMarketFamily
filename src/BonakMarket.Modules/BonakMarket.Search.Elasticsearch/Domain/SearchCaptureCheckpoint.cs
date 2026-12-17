using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Hooks;
using BonakMarket.Domain;

namespace BonakMarket.Search.Elasticsearch.Domain;

/// <summary>Provider-owned proof of source change coverage for an explicit operational epoch.</summary>
[Table("SearchCaptureCheckpoint")]
[Hookable(false)]
[Index(nameof(IndexNamespace), nameof(CoverageEpoch), IsUnique = true, Name = "UX_SearchCaptureCheckpoint_Epoch")]
public sealed class SearchCaptureCheckpoint : BaseEntity
{
    /// <summary>Isolated index namespace.</summary>
    [Required, MaxLength(40)]
    public string IndexNamespace { get; set; }

    /// <summary>Explicit operator-controlled source identity and initialization epoch.</summary>
    public Guid CoverageEpoch { get; set; }

    /// <summary>Fingerprint of the verified source table identities and tracking enablement boundaries.</summary>
    [Required, MaxLength(64)]
    public string SourceSignature { get; set; }

    /// <summary>Last captured source database version, or fixed initialization boundary.</summary>
    public long CapturedThroughVersion { get; set; }

    /// <summary>Current reference kind during initialization; zero after completion.</summary>
    public int BootstrapKind { get; set; }

    /// <summary>Last processed reference primary key in the current initialization kind.</summary>
    public int BootstrapCursor { get; set; }

    /// <summary>Whether all relevant reference owners were enumerated at a stable boundary.</summary>
    public bool BootstrapComplete { get; set; }

    /// <summary>Existing external version boundary after which a full reconciliation must start.</summary>
    public long RequiredSweepAfterVersion { get; set; }

    /// <summary>Whether all index projections are fenced to a completely captured source boundary.</summary>
    public bool ProjectionFenceEstablished { get; set; }

    /// <summary>Whether the lower boundary permits column-mask filtering without deferred earlier changes.</summary>
    public bool ProductColumnMaskSafe { get; set; }

    /// <summary>Fixed upper source version while a multi-page capture window is open.</summary>
    public long? WindowThroughVersion { get; set; }

    /// <summary>Zero-based source kind currently being enumerated.</summary>
    public int WindowSourceKind { get; set; }

    /// <summary>Last durably staged change version within the current source kind.</summary>
    public long WindowCursorVersion { get; set; }

    /// <summary>Last durably staged source primary key at the cursor version.</summary>
    public int WindowCursorRowId { get; set; }

    /// <summary>Sanitized terminal coverage failure; a new epoch is required for recovery.</summary>
    [MaxLength(80)]
    public string FailureCode { get; set; }

    /// <summary>Last committed capture or initialization progress.</summary>
    public DateTime UpdatedOnUtc { get; set; }

    /// <summary>Database-generated optimistic concurrency token.</summary>
    [Timestamp]
    public byte[] RowVersion { get; set; }
}
