using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BonakMarket.Search.Elasticsearch.Models;

/// <summary>Tenant-wide inactive index diagnostic; not a customer result preview.</summary>
public sealed class SearchDiagnosticModel
{
    public int StoreId { get; set; }
    public int LanguageId { get; set; }
    public string Term { get; set; }
    [BindNever]
    public string Status { get; set; }
    [BindNever]
    public int Total { get; set; }
    [BindNever]
    public IReadOnlyList<int> ProductIds { get; set; }
    [BindNever]
    public IReadOnlyList<double> Scores { get; set; }
    [BindNever]
    public IReadOnlyList<SelectListItem> Stores { get; set; }
    [BindNever]
    public IReadOnlyList<SelectListItem> Languages { get; set; }
}
