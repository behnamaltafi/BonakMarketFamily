using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BonakMarket.Search.Elasticsearch.Models;

/// <summary>Complete directional policy for one store/language revision.</summary>
public sealed class SynonymEditorModel
{
    public int StoreId { get; set; }
    public int LanguageId { get; set; }
    public long Revision { get; set; }
    public bool Enabled { get; set; }
    public string RulesText { get; set; }
    [BindNever]
    public bool PreviewValid { get; set; }
    [BindNever]
    public bool Loaded { get; set; }
    [BindNever]
    public IReadOnlyList<SelectListItem> Stores { get; set; }
    [BindNever]
    public IReadOnlyList<SelectListItem> Languages { get; set; }
}
