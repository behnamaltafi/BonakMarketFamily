using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture;

[Important]
internal sealed class ProductManufacturerSearchChangeHook(SearchChangePublisher publisher)
    : ProductReferenceChangeHook<ProductManufacturer>(publisher)
{
    protected override string ProductIdProperty => nameof(ProductManufacturer.ProductId);

    protected override bool HasIndexedChange(IHookedEntity entry) =>
        AnyModified(entry, nameof(ProductManufacturer.ProductId), nameof(ProductManufacturer.ManufacturerId));
}
