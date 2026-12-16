using System;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Seo;
using BonakMarket.Core.Stores;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture;

[Important]
internal sealed class ProductStoreMappingSearchChangeHook(SearchChangePublisher publisher)
    : ProductReferenceChangeHook<StoreMapping>(publisher)
{
    private static readonly string ProductEntityName = NamedEntity.GetEntityName<Product>();

    protected override string ProductIdProperty => nameof(StoreMapping.EntityId);

    protected override bool HasIndexedChange(IHookedEntity entry) =>
        AnyModified(entry, nameof(StoreMapping.EntityId), nameof(StoreMapping.EntityName),
            nameof(StoreMapping.StoreId));

    protected override bool Includes(IHookedEntity entry, bool original) =>
        string.Equals(Read<string>(entry, nameof(StoreMapping.EntityName), original),
            ProductEntityName, StringComparison.OrdinalIgnoreCase);
}
