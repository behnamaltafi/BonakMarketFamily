using System;
using System.Collections.Generic;
using System.Linq;
using BonakMarket;

namespace BonakMarket.Search.Elasticsearch.Indexing.Mapping;

internal static class ProductIndexText
{
    // Native canonicalization is shared by product ingestion and storefront search.
    // Keep token boundaries for phrase analysis; compact names are a separate field.
    internal static string[] Names(IEnumerable<string> values) =>
        values.Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.NormalizePersianText())
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.Ordinal).ToArray();

    internal static string[] CompactNames(IEnumerable<string> values) =>
        values.Select(x => x.NormalizePersianSearch().ToLowerInvariant())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.Ordinal).ToArray();

    // Descriptions may contain HTML. Do not apply plain-text transformations to markup.
    // The description analyzer removes HTML and normalizes tokens at index/search time.
    internal static string[] Descriptions(IEnumerable<string> values) =>
        values.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
}
