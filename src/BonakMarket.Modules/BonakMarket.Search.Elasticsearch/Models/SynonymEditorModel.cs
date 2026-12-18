using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using BonakMarket.Web.Modelling;

namespace BonakMarket.Search.Elasticsearch.Models;

/// <summary>Complete directional policy for one store/language revision.</summary>
[LocalizedDisplay("Plugins.Search.Elasticsearch.Fields.")]
public sealed class SynonymEditorModel
{
    /// <summary>Select the actual store for the requested scope.</summary>
    [LocalizedDisplay("*StoreId")]
    public int StoreId { get; set; }

    /// <summary>Select the published language for the requested scope.</summary>
    [LocalizedDisplay("*LanguageId")]
    public int LanguageId { get; set; }

    /// <summary>Expected policy revision for concurrency validation.</summary>
    [LocalizedDisplay("*Revision")]
    public long Revision { get; set; }

    /// <summary>Enable this store and language policy only.</summary>
    [LocalizedDisplay("*Enabled")]
    public bool Enabled { get; set; }

    /// <summary>One directional rule per line; do not enter personal data.</summary>
    [LocalizedDisplay("*RulesText")]
    public string RulesText { get; set; }

    /// <summary>Whether the current preview passed validation.</summary>
    [BindNever]
    [LocalizedDisplay("*PreviewValid")]
    public bool PreviewValid { get; set; }

    /// <summary>Whether the requested policy was loaded.</summary>
    [BindNever]
    [LocalizedDisplay("*Loaded")]
    public bool Loaded { get; set; }

    /// <summary>Server-provided store choices.</summary>
    [BindNever]
    [LocalizedDisplay("*Stores")]
    public IReadOnlyList<SelectListItem> Stores { get; set; }

    /// <summary>Server-provided published language choices.</summary>
    [BindNever]
    [LocalizedDisplay("*Languages")]
    public IReadOnlyList<SelectListItem> Languages { get; set; }
}
