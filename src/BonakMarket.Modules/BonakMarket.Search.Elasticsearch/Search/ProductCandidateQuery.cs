using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BonakMarket;
using BonakMarket.Core.Search;

namespace BonakMarket.Search.Elasticsearch.Search;

// A bounded literal-only query. This is deliberately not the native Contains,
// StartsWith or ExactMatch implementation; it is an opt-in smart alternative.
internal static class ProductCandidateQuery
{
    internal const int MaxCandidates = 1000;
    internal const int MaxTermLength = 200;
    private const int MaxWords = 12;
    private const int MaxFuzzyWords = 6;
    private const int MaxPrefixExpansions = 20;

    internal static string TryCreate(ProductCandidateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.LanguageId);

        // Preserve explicitly configured exact/prefix modes and advanced syntax
        // on the native SQL path. Never interpret user text as Elasticsearch DSL.
        var raw = request.Term?.Trim();
        if (request.NativeMode != SearchMode.Contains || string.IsNullOrWhiteSpace(raw) ||
            raw.Length > MaxTermLength)
            return null;

        var text = raw.NormalizePersianText();
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTermLength)
            return null;

        bool plain = text.All(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) ||
            c == '\u200C' || c is >= '\u064B' and <= '\u065F' or '\u0670');
        var words = text.Replace('\u200C', ' ').Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Length > MaxWords || !text.Any(char.IsLetterOrDigit))
            return null;

        var alternatives = new List<object>();
        // Raw identifiers are not normalized, stemmed or fuzzied. Punctuated
        // codes are only eligible for exact identifier lookup (not free text).
        if (!plain && !IsTechnicalIdentifier(raw))
            return null;

        if (request.IncludeSku)
            alternatives.Add(Term("sku", raw, 8));
        if (request.IncludeOtherIdentifiers)
        {
            alternatives.Add(Term("gtin", raw, 8));
            alternatives.Add(Term("mpn", raw, 8));
        }

        if (plain)
        {
            var compact = text.NormalizePersianSearch().ToLowerInvariant();
            if (compact.Length == 0)
                return null;

            alternatives.Add(Term("normalizedName", compact, 8));
            alternatives.Add(new { match_phrase = Field("name", new { query = text, boost = 4 }) });
            alternatives.Add(Match("name", text, 3));

            // Prefix on the compact name handles a half-space or joined spelling.
            // The edge-ngram field covers token prefixes within the indexed name.
            if (compact.Length >= 2)
                alternatives.Add(new { prefix = Field("normalizedName", new { value = compact, boost = 2 }) });

            if (words.All(w => w.Length is >= 2 and <= 20))
                alternatives.Add(Match("name.prefix", text, 2));

            // The edge-ngram field stops at 20 chars; bounded phrase-prefix uses
            // full tokens, including longer prefixes, rather than truncating them.
            if (words[^1].Length >= 2)
                alternatives.Add(new
                {
                    match_phrase_prefix = Field("name", new
                    {
                        query = text, max_expansions = MaxPrefixExpansions, boost = 2
                    })
                });

            // Numeric quantities, model numbers and mixed numeric terms must not
            // turn into nearby numbers through typo tolerance. Avoid short words.
            if (!request.Autocomplete && words.Length <= MaxFuzzyWords &&
                words.All(w => w.Length is >= 4 and <= 40 && w.All(char.IsLetter)))
            {
                alternatives.Add(new
                {
                    match = Field("name", new
                    {
                        query = text, @operator = "and", fuzziness = 1, prefix_length = 1,
                        max_expansions = MaxPrefixExpansions, fuzzy_transpositions = true, boost = 1
                    })
                });
                alternatives.Add(Match("name.stemmed", text, 1));
            }

            if (request.IncludeDescription)
                alternatives.Add(Match("shortDescription", text, 1));
        }

        if (alternatives.Count == 0)
            return null;

        // One search response returns every candidate or a clear overflow. SQL
        // must still authorize and filter the complete set before count/paging.
        // No store/ACL hints are trusted for excluding or exposing products.
        return JsonSerializer.Serialize(new
        {
            size = MaxCandidates + 1,
            track_total_hits = MaxCandidates + 1,
            _source = false,
            docvalue_fields = new[] { "productId", "languageId" },
            timeout = "500ms",
            sort = new object[] { new { _score = "desc" }, new { productId = "asc" } },
            query = new
            {
                @bool = new
                {
                    filter = new object[]
                    {
                        new { term = new { languageId = request.LanguageId } },
                        new { term = new { published = true } },
                        new { term = new { deleted = false } }
                    },
                    must = new[] { new { dis_max = new { queries = alternatives, tie_breaker = 0.0 } } }
                }
            }
        });
    }

    private static bool IsTechnicalIdentifier(string value) =>
        value.Any(char.IsDigit) && value.Any(char.IsLetter) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/');

    private static object Term(string field, string value, int boost) =>
        new { term = Field(field, new { value, boost }) };

    private static object Match(string field, string query, int boost) =>
        new { match = Field(field, new { query, @operator = "and", boost }) };

    private static Dictionary<string, object> Field(string field, object definition) =>
        new() { [field] = definition };
}
