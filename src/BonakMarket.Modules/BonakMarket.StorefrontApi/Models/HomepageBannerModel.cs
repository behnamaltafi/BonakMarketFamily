using BonakMarket.Web.Modelling;

namespace BonakMarket.StorefrontApi.Models;

[LocalizedDisplay("Plugins.StorefrontApi.Home.Fields.")]
public sealed class HomepageBannerModel
{
    [LocalizedDisplay("*ImageId")]
    public int? ImageId { get; set; }

    [LocalizedDisplay("*TargetProductId")]
    public int? TargetProductId { get; set; }

    [LocalizedDisplay("*TargetCategoryId")]
    public int? TargetCategoryId { get; set; }
}
