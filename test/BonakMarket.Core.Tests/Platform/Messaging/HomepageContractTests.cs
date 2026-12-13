using System.Linq;
using NUnit.Framework;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class HomepageContractTests
{
    [Test]
    public void Layout_roundtrips_with_stable_slots_and_curated_order()
    {
        var rows = HomepageLayoutPolicy.Defaults();
        rows[5].Kind = HomepageSectionKind.CuratedProducts;
        rows[5].ProductIds = "37, 2, 15";
        rows[5].DisplayOrder = 1;
        Assert.That(HomepageLayoutPolicy.TryRead(HomepageLayoutPolicy.Serialize(rows), out var saved), Is.True);
        Assert.That(saved.Count, Is.EqualTo(HomepageLayoutPolicy.SectionCount));
        Assert.That(saved[5].ProductIds, Is.EqualTo("37,2,15"));
        Assert.That(saved[5].DisplayOrder, Is.EqualTo(1));
    }

    [TestCase("1,1")]
    [TestCase("0")]
    [TestCase("1,-2")]
    [TestCase("1,")]
    [TestCase("1,2,3,4,5,6,7,8,9,10,11,12,13")]
    public void Invalid_product_selections_are_rejected(string input)
        => Assert.That(HomepageLayoutPolicy.TryProductIds(input, out _), Is.False);

    [Test]
    public void Malformed_layout_and_multiple_banner_targets_fail_closed()
    {
        Assert.That(HomepageLayoutPolicy.TryRead("{}", out var rows), Is.False);
        Assert.That(rows.All(x => x.Kind == HomepageSectionKind.Disabled), Is.True);
        rows[0].Kind = HomepageSectionKind.Banners;
        rows[0].Banners[0].ImageId = 1;
        rows[0].Banners[0].TargetCategoryId = 2;
        rows[0].Banners[0].TargetProductId = 3;
        Assert.That(HomepageLayoutPolicy.IsValid(rows), Is.False);
    }

    [TestCase("file/homepage", "image/png", false, false, false, true)]
    [TestCase("file/homepage/offers", "image/webp", false, false, false, true)]
    [TestCase("file/homepage-private", "image/png", false, false, false, false)]
    [TestCase("customer", "image/png", false, false, false, false)]
    [TestCase("file/homepage", "image/svg+xml", false, false, false, false)]
    [TestCase("file/homepage", "image/png", true, false, false, false)]
    [TestCase("file/homepage", "image/png", false, true, false, false)]
    [TestCase("file/homepage", "image/png", false, false, true, false)]
    public void Banner_media_requires_explicit_public_folder_and_raster_type(string directory, string mimeType,
        bool deleted, bool hidden, bool transient, bool expected)
        => Assert.That(HomepageBannerMedia.IsAllowed(directory, mimeType, deleted, hidden, transient), Is.EqualTo(expected));

    [Test]
    public void Homepage_is_public_catalog_with_explicit_dtos()
    {
        Assert.That(typeof(HomepageController).GetMethod("Get").IsDefined(typeof(PublicCatalogAttribute), true), Is.True);
        Assert.That(typeof(HomepageBannerDto).GetProperties().Select(x => x.Name),
            Is.EquivalentTo(new[] { "MediaFileId", "ImageUrl", "ProductId", "CategoryId" }));
    }
}
