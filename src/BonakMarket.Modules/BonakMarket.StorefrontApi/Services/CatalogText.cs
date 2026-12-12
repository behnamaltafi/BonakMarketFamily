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
    internal static bool UseNormalizedSearch(string term) => term.IsPlainPersianSearch();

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
            predicate = predicate.Or(Match<Product>(x => x.Sku, term, mode, normalize: false));
        if (description)
            predicate = predicate.Or(Match<Product>(x => x.ShortDescription, text, mode));

        return source.Where(predicate);
    }

    private static Expression<Func<T, bool>> Match<T>(Expression<Func<T, string>> field, string term, SearchMode mode, bool normalize = true)
    {
        // SKU is a technical identifier: preserve the original characters and native search mode.
        var value = normalize
            ? StringExtensions.PersianSearchValueExpression(field, term).Body
            : Expression.Coalesce(field.Body, Expression.Constant(string.Empty));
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
