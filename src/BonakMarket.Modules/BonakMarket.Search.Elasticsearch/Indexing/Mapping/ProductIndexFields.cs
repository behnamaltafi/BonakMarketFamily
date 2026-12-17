using System.Collections.Generic;
using BonakMarket.Core.Catalog.Products;

namespace BonakMarket.Search.Elasticsearch.Indexing.Mapping;

// Keep the native pre-save hook and CT mask classifier aligned with the
// exact base Product fields used by ProductIndexProjection and its filters.
internal static class ProductIndexFields
{
    internal static readonly IReadOnlyList<string> IndexedProperties =
    [
        nameof(Product.Name), nameof(Product.ShortDescription), nameof(Product.MetaKeywords),
        nameof(Product.Sku), nameof(Product.Gtin), nameof(Product.ManufacturerPartNumber),
        nameof(Product.Published), nameof(Product.Deleted), nameof(Product.IsSystemProduct),
        nameof(Product.Visibility), nameof(Product.LimitedToStores), nameof(Product.SubjectToAcl)
    ];
}
