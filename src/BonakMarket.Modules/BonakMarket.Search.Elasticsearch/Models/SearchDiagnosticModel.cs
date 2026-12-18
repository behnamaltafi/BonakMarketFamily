using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using BonakMarket.Web.Modelling;

namespace BonakMarket.Search.Elasticsearch.Models;

/// <summary>Tenant-wide inactive index diagnostic; not a customer result preview.</summary>
[LocalizedDisplay("Plugins.Search.Elasticsearch.Fields.")]
public sealed class SearchDiagnosticModel
{
    /// <summary>Select the actual store for the requested scope.</summary>
    [LocalizedDisplay("*StoreId")]
    public int StoreId { get; set; }

    /// <summary>Select the published language for the requested scope.</summary>
    [LocalizedDisplay("*LanguageId")]
    public int LanguageId { get; set; }

    /// <summary>Enter a literal search term of at most 200 characters.</summary>
    [LocalizedDisplay("*Term")]
    public string Term { get; set; }

    /// <summary>Provider candidate response status, not a customer result.</summary>
    [BindNever]
    [LocalizedDisplay("*Status")]
    public string Status { get; set; }

    /// <summary>Count returned by the candidate reader.</summary>
    [BindNever]
    [LocalizedDisplay("*Total")]
    public int Total { get; set; }

    /// <summary>Bounded list of diagnostic candidate identifiers.</summary>
    [BindNever]
    [LocalizedDisplay("*ProductIds")]
    public IReadOnlyList<int> ProductIds { get; set; }

    /// <summary>Diagnostic candidate match ranks.</summary>
    [BindNever]
    [LocalizedDisplay("*Scores")]
    public IReadOnlyList<double> Scores { get; set; }

    /// <summary>Server-provided store choices.</summary>
    [BindNever]
    [LocalizedDisplay("*Stores")]
    public IReadOnlyList<SelectListItem> Stores { get; set; }

    /// <summary>Server-provided published language choices.</summary>
    [BindNever]
    [LocalizedDisplay("*Languages")]
    public IReadOnlyList<SelectListItem> Languages { get; set; }
}
