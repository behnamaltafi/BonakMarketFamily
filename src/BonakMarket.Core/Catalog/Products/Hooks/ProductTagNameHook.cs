using BonakMarket.Core.Data;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Catalog.Products;

[Important]
internal class ProductTagNameHook : DbSaveHook<ProductTag>
{
    protected override HookResult OnInserting(ProductTag entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(ProductTag.Name));
        return HookResult.Ok;
    }

    protected override HookResult OnUpdating(ProductTag entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(ProductTag.Name));
        return HookResult.Ok;
    }
}
