using BonakMarket.Core.Catalog.Products;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Queries;

// Native relationship rows remain the source of truth. Apply the strict storefront scope
// before limiting results, unlike the MVC cross-sell component's bounded overfetch.
internal static class ProductRecommendationQueries
{
    internal static int CrossSellLimit(int configured, int? requested) =>
        Math.Clamp(Math.Min(configured, requested ?? StorefrontLimits.MaxPageSize), 0, StorefrontLimits.MaxPageSize);

    internal static IQueryable<Product> Related(IQueryable<Product> visible, IQueryable<RelatedProduct> relations, int productId)
    {
        var ranked = relations.Where(x => x.ProductId1 == productId && x.ProductId2 != productId)
            .GroupBy(x => x.ProductId2)
            .Select(g => new { ProductId = g.Key, Rank = g.Min(x => x.DisplayOrder) });

        return from product in visible
               join relation in ranked on product.Id equals relation.ProductId
               orderby relation.Rank, product.Id
               select product;
    }

    internal static IQueryable<Product> CrossSells(IQueryable<Product> visible, IQueryable<CrossSellProduct> relations,
        IQueryable<int> sourceIds, int[] excludedIds)
    {
        var ranked = relations.Where(x => sourceIds.Contains(x.ProductId1) && !excludedIds.Contains(x.ProductId2))
            .GroupBy(x => x.ProductId2)
            .Select(g => new { ProductId = g.Key, Rank = g.Min(x => x.Id) });

        return from product in visible
               join relation in ranked on product.Id equals relation.ProductId
               orderby relation.Rank, product.Id
               select product;
    }
}
