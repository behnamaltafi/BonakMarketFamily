using BonakMarket.Core.Data;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Catalog.Attributes;

[Important]
internal class SpecificationAttributeNameHook : DbSaveHook<SpecificationAttribute>
{
    protected override HookResult OnInserting(SpecificationAttribute entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(SpecificationAttribute.Name));
        return HookResult.Ok;
    }

    protected override HookResult OnUpdating(SpecificationAttribute entity, IHookedEntity entry)
    {
        CatalogNameNormalization.Apply(entry, nameof(SpecificationAttribute.Name));
        return HookResult.Ok;
    }
}
