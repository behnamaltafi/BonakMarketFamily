using System.Linq;
using NUnit.Framework;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.StorefrontApi.Queries;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class ProductRecommendationTests
{
    [Test]
    public void RelatedUsesDisplayOrderExcludesSelfAndFiltersBeforeLimit()
    {
        var visible = new[] { new Product { Id = 1 }, new Product { Id = 3 }, new Product { Id = 4 } }.AsQueryable();
        var relations = new[]
        {
            new RelatedProduct { ProductId1 = 1, ProductId2 = 1, DisplayOrder = 0 },
            new RelatedProduct { ProductId1 = 1, ProductId2 = 2, DisplayOrder = 0 },
            new RelatedProduct { ProductId1 = 1, ProductId2 = 4, DisplayOrder = 1 },
            new RelatedProduct { ProductId1 = 1, ProductId2 = 3, DisplayOrder = 2 },
            new RelatedProduct { ProductId1 = 1, ProductId2 = 4, DisplayOrder = 3 },
            new RelatedProduct { ProductId1 = 3, ProductId2 = 1, DisplayOrder = 0 }
        }.AsQueryable();

        var ids = ProductRecommendationQueries.Related(visible, relations, 1).Take(2).Select(x => x.Id).ToArray();
        Assert.That(ids, Is.EqualTo(new[] { 4, 3 }));
    }

    [Test]
    public void CrossSellsExcludeCartProductsAndDeduplicateInNativeOrder()
    {
        var visible = new[] { 1, 2, 3, 5, 6, 7 }.Select(id => new Product { Id = id }).AsQueryable();
        var relations = new[]
        {
            new CrossSellProduct { Id = 1, ProductId1 = 1, ProductId2 = 4 },
            new CrossSellProduct { Id = 2, ProductId1 = 1, ProductId2 = 2 },
            new CrossSellProduct { Id = 3, ProductId1 = 1, ProductId2 = 6 },
            new CrossSellProduct { Id = 4, ProductId1 = 2, ProductId2 = 6 },
            new CrossSellProduct { Id = 5, ProductId1 = 2, ProductId2 = 5 },
            new CrossSellProduct { Id = 6, ProductId1 = 3, ProductId2 = 7 }
        }.AsQueryable();

        var ids = ProductRecommendationQueries.CrossSells(visible, relations,
            new[] { 1, 2 }.AsQueryable(), new[] { 1, 2, 3 }).Take(2).Select(x => x.Id).ToArray();
        Assert.That(ids, Is.EqualTo(new[] { 6, 5 }));
    }

    [TestCase(0, 10, 0)]
    [TestCase(-1, 10, 0)]
    [TestCase(8, 10, 8)]
    [TestCase(8, 3, 3)]
    [TestCase(8, null, 8)]
    [TestCase(200, null, 100)]
    public void CrossSellLimitHonorsNativeSettingsAndRequest(int configured, int? requested, int expected)
    {
        Assert.That(ProductRecommendationQueries.CrossSellLimit(configured, requested), Is.EqualTo(expected));
    }
}
