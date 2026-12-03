using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query;
using BonakMarket.Linq;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Catalog.Search;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Search;

namespace BonakMarket.StorefrontApi.Services;

internal static class CatalogText
{
    internal static string Normalize(string value) => value.NormalizePersianSearch();

    internal static IQueryable<T> WhereNormalizedContains<T>(IQueryable<T> query, string search,
        params Expression<Func<T, string>>[] fields)
    {
        var term = Normalize(search);
        if (term.Length == 0 || fields.Length == 0)
            return query;

        Expression<Func<T, bool>> predicate = null;
        foreach (var field in fields)
        {
            var condition = Match(field, term, SearchMode.Contains);
            predicate = predicate == null ? condition : predicate.Or(condition);
        }

        return query.Where(predicate);
    }

    // Preserve native parsing for advanced terms and non-Persian text.
    internal static bool UseNormalizedSearch(string term)
    {
        var normalized = term.NormalizePersianText();
        return !string.IsNullOrEmpty(normalized) &&
            (normalized.Any(c => c >= '\u0600' && c <= '\u06ff' && char.IsLetter(c)) ||
             term.Any(c => c is >= '\u0660' and <= '\u0669' or >= '\u06F0' and <= '\u06F9')) &&
            normalized.All(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || c == '\u200c' ||
                c is >= '\u064b' and <= '\u065f' or '\u0670') &&
            Normalize(term).Length > 0;
    }

    internal static IQueryable<Product> ApplyNormalizedSearch(IQueryable<Product> source,
        IQueryable<LocalizedProperty> translations, string term, string[] fields, SearchMode mode, int languageId)
    {
        var text = Normalize(term);
        if (text.Length == 0)
            return source;

        var name = fields.Contains(CatalogSearchQuery.KnownFilters.Name);
        var sku = fields.Contains(CatalogSearchQuery.KnownFilters.Sku);
        var description = fields.Contains(CatalogSearchQuery.KnownFilters.ShortDescription);
        var localized = translations.Where(x => x.LanguageId == languageId && x.LocaleKeyGroup == nameof(Product) &&
            ((name && x.LocaleKey == nameof(Product.Name)) || (description && x.LocaleKey == nameof(Product.ShortDescription))))
            .Where(Match<LocalizedProperty>(x => x.LocaleValue, text, mode));

        Expression<Func<Product, bool>> predicate = x => localized.Any(t => t.EntityId == x.Id);
        if (name)
            predicate = predicate.Or(Match<Product>(x => x.Name, text, mode));
        if (sku)
            predicate = predicate.Or(Match<Product>(x => x.Sku, text, mode));
        if (description)
            predicate = predicate.Or(Match<Product>(x => x.ShortDescription, text, mode));

        return source.Where(predicate);
    }

    private static Expression<Func<T, bool>> Match<T>(Expression<Func<T, string>> field, string term, SearchMode mode)
    {
        var normalize = StringExtensions.PersianSearchValueExpression();
        var value = ReplacingExpressionVisitor.Replace(normalize.Parameters[0], field.Body, normalize.Body);
        Expression<Func<string, bool>> match = mode switch
        {
            SearchMode.ExactMatch => x => x == term,
            SearchMode.StartsWith => x => x.StartsWith(term),
            _ => x => x.Contains(term)
        };
        var body = ReplacingExpressionVisitor.Replace(match.Parameters[0], value, match.Body);
        return Expression.Lambda<Func<T, bool>>(body, field.Parameters);
    }
}
