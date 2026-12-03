using BonakMarket.Core.Data;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Catalog.Attributes;

[Important]
internal class ProductAttributeOptionNameHook : DbSaveHook<ProductAttributeOption>
{
    protected override HookResult OnInserting(ProductAttributeOption entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(ProductAttributeOption.Name));
        return HookResult.Ok;
    }

    protected override HookResult OnUpdating(ProductAttributeOption entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(ProductAttributeOption.Name));
        return HookResult.Ok;
    }
}
