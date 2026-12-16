using System;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Localization;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture;

[Important]
internal sealed class ProductLocalizationSearchChangeHook(SearchChangePublisher publisher)
    : ProductReferenceChangeHook<LocalizedProperty>(publisher)
{
    protected override string ProductIdProperty => nameof(LocalizedProperty.EntityId);

    protected override bool HasIndexedChange(IHookedEntity entry) =>
        AnyModified(entry, nameof(LocalizedProperty.EntityId), nameof(LocalizedProperty.LanguageId),
            nameof(LocalizedProperty.LocaleKeyGroup), nameof(LocalizedProperty.LocaleKey),
            nameof(LocalizedProperty.LocaleValue), nameof(LocalizedProperty.IsHidden));

    protected override bool Includes(IHookedEntity entry, bool original)
    {
        if (Read<bool>(entry, nameof(LocalizedProperty.IsHidden), original) ||
            !string.Equals(Read<string>(entry, nameof(LocalizedProperty.LocaleKeyGroup), original),
                nameof(Product), StringComparison.OrdinalIgnoreCase))
            return false;

        var key = Read<string>(entry, nameof(LocalizedProperty.LocaleKey), original);
        return string.Equals(key, nameof(Product.Name), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, nameof(Product.ShortDescription), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, nameof(Product.MetaKeywords), StringComparison.OrdinalIgnoreCase);
    }
}
