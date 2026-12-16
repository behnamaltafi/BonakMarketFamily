using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture;

[Important]
internal sealed class ProductCategorySearchChangeHook(SearchChangePublisher publisher)
    : ProductReferenceChangeHook<ProductCategory>(publisher)
{
    protected override string ProductIdProperty => nameof(ProductCategory.ProductId);

    protected override bool HasIndexedChange(IHookedEntity entry) =>
        AnyModified(entry, nameof(ProductCategory.ProductId), nameof(ProductCategory.CategoryId),
            nameof(ProductCategory.IsSystemMapping));

    protected override bool Includes(IHookedEntity entry, bool original) =>
        !Read<bool>(entry, nameof(ProductCategory.IsSystemMapping), original);
}
