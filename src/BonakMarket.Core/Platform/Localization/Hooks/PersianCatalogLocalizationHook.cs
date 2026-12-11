using BonakMarket.Core.Catalog;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Data.Hooks;
using BonakMarket.Engine.Modularity;

namespace BonakMarket.Core.Localization;

[Important]
[Order(-100)]
internal class PersianCatalogLocalizationHook : AsyncDbSaveHook<LocalizedProperty>
{
    private readonly Lazy<ILanguageService> _languages;
    private HashSet<int> _persianLanguageIds;

    public PersianCatalogLocalizationHook(Lazy<ILanguageService> languages)
    {
        _languages = languages;
    }

    protected override Task<HookResult> OnInsertingAsync(LocalizedProperty entity, IHookedEntity entry, CancellationToken cancelToken)
        => NormalizeAsync(entity, entry);

    protected override Task<HookResult> OnUpdatingAsync(LocalizedProperty entity, IHookedEntity entry, CancellationToken cancelToken)
        => NormalizeAsync(entity, entry);

    public override Task OnBeforeSaveCompletedAsync(IEnumerable<IHookedEntity> entries, CancellationToken cancelToken)
    {
        _persianLanguageIds = null;
        return Task.CompletedTask;
    }

    private async Task<HookResult> NormalizeAsync(LocalizedProperty entity, IHookedEntity entry)
    {
        if (!IsCatalogName(entity))
        {
            // Void is cached by the native hook registry for this entity type/state.
            return HookResult.Ok;
        }

        if (entry.InitialState != BonakMarket.Data.EntityState.Added && !entry.IsPropertyModified(nameof(LocalizedProperty.LocaleValue)))
        {
            return HookResult.Ok;
        }

        _persianLanguageIds ??= (await _languages.Value.GetAllLanguagesAsync(includeHidden: true))
            .Where(x => IsPersianCulture(x.LanguageCulture))
            .Select(x => x.Id).ToHashSet();

        if (_persianLanguageIds.Contains(entity.LanguageId))
        {
            CatalogNameNormalization.Apply(entry, nameof(LocalizedProperty.LocaleValue));
        }

        return HookResult.Ok;
    }

    private static bool IsCatalogName(LocalizedProperty entity)
    {
        bool isCatalogName = entity.LocaleKey == "Name" && entity.LocaleKeyGroup is
            nameof(Product) or nameof(Category) or nameof(Manufacturer) or nameof(ProductTag) or
            nameof(ProductAttribute) or nameof(ProductAttributeOption) or nameof(ProductVariantAttributeValue) or
            nameof(SpecificationAttribute) or nameof(SpecificationAttributeOption);

        return isCatalogName || (entity.LocaleKeyGroup == nameof(Category) && entity.LocaleKey == nameof(Category.FullName));
    }

    internal static bool IsPersianCulture(string culture) =>
        string.Equals(culture, "fa", StringComparison.OrdinalIgnoreCase) ||
        culture?.StartsWith("fa-", StringComparison.OrdinalIgnoreCase) == true;
}
