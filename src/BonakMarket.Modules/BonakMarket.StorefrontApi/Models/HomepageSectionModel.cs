using BonakMarket.Web.Modelling;

namespace BonakMarket.StorefrontApi.Models;

[LocalizedDisplay("Plugins.StorefrontApi.Home.Fields.")]
public sealed class HomepageSectionModel
{
    [LocalizedDisplay("*Kind")]
    public HomepageSectionKind Kind { get; set; }

    [LocalizedDisplay("*DisplayOrder")]
    public int DisplayOrder { get; set; }

    [LocalizedDisplay("*TitleEn")]
    public string TitleEn { get; set; }

    [LocalizedDisplay("*TitleFa")]
    public string TitleFa { get; set; }

    [LocalizedDisplay("*ItemLimit")]
    public int ItemLimit { get; set; } = 8;

    [LocalizedDisplay("*ProductIds")]
    public string ProductIds { get; set; }

    [LocalizedDisplay("*Banners")]
    public List<HomepageBannerModel> Banners { get; set; } = new();
}
