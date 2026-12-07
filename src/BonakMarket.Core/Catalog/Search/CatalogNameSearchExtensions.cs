using BonakMarket.Core.Rules;
using BonakMarket.Core.Rules.Filters;

namespace BonakMarket.Core.Catalog.Search;

public static class CatalogNameSearchExtensions
{
    /// <summary>
    /// Applies native catalog name filters and preserves advanced filter syntax.
    /// </summary>
    public static IQueryable<T> ApplyCatalogNameSearch<T>(this IQueryable<T> query, string term,
        params Expression<Func<T, string>>[] fields) where T : class
    {
        if (term.IsPlainPersianSearch())
        {
            term = NormalizeFilterTerm(term);
            fields = fields.Select(field => StringExtensions.PersianSearchValueExpression(field, term)).ToArray();
        }

        return query.ApplySearchFilter(term, LogicalRuleOperator.Or, fields);
    }

    // The existing DSL interprets whitespace and AND/OR tokens; preserve those boundaries.
    internal static string NormalizeFilterTerm(string term) => string.Join(" ",
        term.NormalizePersianText().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.NormalizePersianSearch()).Where(x => x.Length > 0));
}
