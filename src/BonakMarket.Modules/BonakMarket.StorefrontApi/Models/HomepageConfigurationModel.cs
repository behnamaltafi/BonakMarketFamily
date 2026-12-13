using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using BonakMarket.Web.Modelling;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Models;

[LocalizedDisplay("Plugins.StorefrontApi.Home.Fields.")]
public sealed class HomepageConfigurationModel : ModelBase
{
    // Public constants are also accessible to runtime-compiled Razor views.
    public const int MaxItems = HomepageLayoutPolicy.MaxItems;
    public const int MaxOrder = HomepageLayoutPolicy.MaxOrder;
    public const int MaxTitleLength = HomepageLayoutPolicy.MaxTitleLength;

    [LocalizedDisplay("*StoreId")]
    public int StoreId { get; set; }

    [LocalizedDisplay("*Sections")]
    public List<HomepageSectionModel> Sections { get; set; } = new();

    [BindNever]
    public IReadOnlyList<SelectListItem> Stores { get; set; } = Array.Empty<SelectListItem>();

    [BindNever]
    public IReadOnlyList<SelectListItem> Kinds { get; set; } = Array.Empty<SelectListItem>();
}
