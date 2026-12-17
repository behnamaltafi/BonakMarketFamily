using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Hooks;
using BonakMarket.Domain;

namespace BonakMarket.Search.Elasticsearch.Domain;

/// <summary>Coalesced dirty product identity. Existing Messaging remains the delivery queue.</summary>
[Table("SearchIndexWork")]
[Hookable(false)]
[Index(nameof(IndexNamespace), nameof(ProductId), IsUnique = true, Name = "UX_SearchIndexWork_Product")]
[Index(nameof(IndexNamespace), nameof(ChangedOnUtc), nameof(Id), Name = "IX_SearchIndexWork_Changed")]
public sealed class SearchIndexWork : BaseEntity
{
    /// <summary>Isolated tenant namespace.</summary>
    [Required, MaxLength(40)]
    public string IndexNamespace { get; set; }

    /// <summary>Native product identity.</summary>
    public int ProductId { get; set; }

    /// <summary>Latest dirty revision.</summary>
    public long Revision { get; set; }

    /// <summary>Last acknowledged dirty revision.</summary>
    public long ProcessedRevision { get; set; }

    /// <summary>Most recent dirty notification time.</summary>
    public DateTime ChangedOnUtc { get; set; }

    /// <summary>Database-generated optimistic concurrency token.</summary>
    [Timestamp]
    public byte[] RowVersion { get; set; }
}
