using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BonakMarket;
using BonakMarket.Core.Search;
using BonakMarket.Search.Elasticsearch.Search.Synonyms;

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

    internal static string TryCreate(ProductCandidateRequest request, SynonymSnapshot synonyms = null)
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
            alternatives.Add(Rank(ProductMatchTier.ExactIdentifier, Term("sku", raw)));
        if (request.IncludeOtherIdentifiers)
        {
            alternatives.Add(Rank(ProductMatchTier.ExactIdentifier, Term("gtin", raw)));
            alternatives.Add(Rank(ProductMatchTier.ExactIdentifier, Term("mpn", raw)));
        }

        if (plain)
        {
            var compact = text.NormalizePersianSearch().ToLowerInvariant();
            if (compact.Length == 0)
                return null;

            alternatives.Add(Rank(ProductMatchTier.ExactName, Term("normalizedName", compact)));
            alternatives.Add(Rank(ProductMatchTier.NamePhrase,
                new { match_phrase = Field("name", new { query = text, slop = 0 }) }));
            alternatives.Add(Rank(ProductMatchTier.AllNameTokens, Match("name", text)));

            // Prefix on the compact name handles a half-space or joined spelling.
            // The edge-ngram field covers token prefixes within the indexed name.
            if (compact.Length >= 2)
                alternatives.Add(Rank(ProductMatchTier.WholeNamePrefix,
                    new { prefix = Field("normalizedName", new { value = compact }) }));

            if (words.All(w => w.Length is >= 2 and <= 20))
                alternatives.Add(Rank(ProductMatchTier.NameTokenPrefix, Match("name.prefix", text)));

            // The edge-ngram field stops at 20 chars; bounded phrase-prefix uses
            // full tokens, including longer prefixes, rather than truncating them.
            if (words[^1].Length >= 2)
                alternatives.Add(Rank(ProductMatchTier.NamePhrasePrefix, new
                {
                    match_phrase_prefix = Field("name", new
                    {
                        query = text, slop = 0, max_expansions = MaxPrefixExpansions
                    })
                }));

            // Numeric quantities, model numbers and mixed numeric terms must not
            // turn into nearby numbers through typo tolerance. Avoid short words.
            if (!request.Autocomplete && words.Length <= MaxFuzzyWords &&
                words.All(w => w.Length is >= 4 and <= 40 && w.All(char.IsLetter)))
            {
                alternatives.Add(Rank(ProductMatchTier.FuzzyName, new
                {
                    match = Field("name", new
                    {
                        query = text, @operator = "and", fuzziness = 1, prefix_length = 1,
                        max_expansions = MaxPrefixExpansions, fuzzy_transpositions = true
                    })
                }));
                alternatives.Add(Rank(ProductMatchTier.StemmedName, Match("name.stemmed", text)));
            }

            if (request.IncludeDescription)
                alternatives.Add(Rank(ProductMatchTier.Description, Match("shortDescription", text)));

            // Expand only a complete literal textual term. Never expand into
            // identifier fields, prefixes, fuzzy terms or descriptions.
            if (synonyms != null && synonyms.StoreId == request.StoreId &&
                synonyms.LanguageId == request.LanguageId)
            {
                foreach (var target in synonyms.Expand(raw))
                {
                    alternatives.Add(Rank(ProductMatchTier.SynonymName,
                        Term("normalizedName", target.NormalizePersianSearch().ToLowerInvariant())));
                    alternatives.Add(Rank(ProductMatchTier.SynonymName,
                        new { match_phrase = Field("name", new { query = target, slop = 0 }) }));
                }
            }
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

    // Fixed score per tier plus dis_max(tie_breaker=0) makes the strongest
    // matching tier authoritative. BM25 and overlapping weak clauses cannot
    // elevate a lower-priority result above an exact match.
    private static object Rank(ProductMatchTier tier, object filter) =>
        new { constant_score = new { filter, boost = (int)tier } };

    private static object Term(string field, string value) =>
        new { term = Field(field, new { value }) };

    private static object Match(string field, string query) =>
        new { match = Field(field, new { query, @operator = "and" }) };

    private static Dictionary<string, object> Field(string field, object definition) =>
        new() { [field] = definition };
}
