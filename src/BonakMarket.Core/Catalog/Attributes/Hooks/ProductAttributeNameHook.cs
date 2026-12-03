using BonakMarket.Core.Data;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Catalog.Attributes;

[Important]
internal class ProductAttributeNameHook : DbSaveHook<ProductAttribute>
{
    protected override HookResult OnInserting(ProductAttribute entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(ProductAttribute.Name));
        return HookResult.Ok;
    }

    protected override HookResult OnUpdating(ProductAttribute entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(ProductAttribute.Name));
        return HookResult.Ok;
    }
}
