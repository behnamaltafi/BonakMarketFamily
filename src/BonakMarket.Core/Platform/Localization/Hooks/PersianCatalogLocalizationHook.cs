using BonakMarket.Core.Catalog;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Localization;

[Important]
internal class PersianCatalogLocalizationHook : DbSaveHook<LocalizedProperty>
{
    private readonly Lazy<ILanguageService> _languages;

    public PersianCatalogLocalizationHook(Lazy<ILanguageService> languages)
    {
        _languages = languages;
    }

    protected override HookResult OnInserting(LocalizedProperty entity, IHookedEntity entry)
        => Normalize(entity, entry);

    protected override HookResult OnUpdating(LocalizedProperty entity, IHookedEntity entry)
        => Normalize(entity, entry);

    private HookResult Normalize(LocalizedProperty entity, IHookedEntity entry)
    {
        bool isCatalogName = entity.LocaleKey == "Name" && entity.LocaleKeyGroup is
            nameof(Product) or nameof(Category) or nameof(Manufacturer) or nameof(ProductTag) or
            nameof(ProductAttribute) or nameof(ProductAttributeOption) or nameof(ProductVariantAttributeValue) or
            nameof(SpecificationAttribute) or nameof(SpecificationAttributeOption);

        if (!isCatalogName && !(entity.LocaleKeyGroup == nameof(Category) && entity.LocaleKey == nameof(Category.FullName)))
        {
            return HookResult.Void;
        }

        var language = _languages.Value.GetAllLanguages(includeHidden: true).FirstOrDefault(x => x.Id == entity.LanguageId);
        if (language?.LanguageCulture == "fa" || language?.LanguageCulture?.StartsWith("fa-", StringComparison.OrdinalIgnoreCase) == true)
        {
            CatalogNameNormalization.Apply(entry, nameof(LocalizedProperty.LocaleValue));
        }

        return HookResult.Ok;
    }
}
