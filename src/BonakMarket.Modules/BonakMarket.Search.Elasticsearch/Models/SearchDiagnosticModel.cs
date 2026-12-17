using BonakMarket.Web.Modelling;
using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ModelBinding;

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
    [BindNever]
    /// <summary>Provider candidate response status, not a customer result.</summary>
    [LocalizedDisplay("*Status")]
    public string Status { get; set; }
    [BindNever]
    /// <summary>Count returned by the candidate reader.</summary>
    [LocalizedDisplay("*Total")]
    public int Total { get; set; }
    [BindNever]
    /// <summary>Bounded list of diagnostic candidate identifiers.</summary>
    [LocalizedDisplay("*ProductIds")]
    public IReadOnlyList<int> ProductIds { get; set; }
    [BindNever]
    /// <summary>Diagnostic candidate match ranks.</summary>
    [LocalizedDisplay("*Scores")]
    public IReadOnlyList<double> Scores { get; set; }
    [BindNever]
    /// <summary>Server-provided store choices.</summary>
    [LocalizedDisplay("*Stores")]
    public IReadOnlyList<SelectListItem> Stores { get; set; }
    [BindNever]
    /// <summary>Server-provided published language choices.</summary>
    [LocalizedDisplay("*Languages")]
    public IReadOnlyList<SelectListItem> Languages { get; set; }
}
