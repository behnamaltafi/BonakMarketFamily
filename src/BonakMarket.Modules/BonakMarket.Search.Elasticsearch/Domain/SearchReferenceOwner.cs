using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Hooks;
using BonakMarket.Domain;

namespace BonakMarket.Search.Elasticsearch.Domain;

/// <summary>Last captured eligible product owner of a source reference; never stores catalog text.</summary>
[Table("SearchReferenceOwner")]
[Hookable(false)]
[Index(nameof(IndexNamespace), nameof(CoverageEpoch), nameof(SourceKind), nameof(SourceRowId),
    IsUnique = true, Name = "UX_SearchReferenceOwner_Source")]
public sealed class SearchReferenceOwner : BaseEntity
{
    /// <summary>Isolated index namespace.</summary>
    [Required, MaxLength(40)]
    public string IndexNamespace { get; set; }

    /// <summary>Initialization epoch of the reference map.</summary>
    public Guid CoverageEpoch { get; set; }

    /// <summary>Fixed source table kind, not a user-provided table name.</summary>
    public int SourceKind { get; set; }

    /// <summary>Native reference primary key.</summary>
    public int SourceRowId { get; set; }

    /// <summary>Relevant native product identity at the captured boundary.</summary>
    public int ProductId { get; set; }
}
