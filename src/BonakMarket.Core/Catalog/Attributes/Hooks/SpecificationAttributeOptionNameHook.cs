using BonakMarket.Core.Data;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Catalog.Attributes;

[Important]
internal class SpecificationAttributeOptionNameHook : DbSaveHook<SpecificationAttributeOption>
{
    protected override HookResult OnInserting(SpecificationAttributeOption entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(SpecificationAttributeOption.Name));
        return HookResult.Ok;
    }

    protected override HookResult OnUpdating(SpecificationAttributeOption entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(SpecificationAttributeOption.Name));
        return HookResult.Ok;
    }
}
