using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using BonakMarket;

namespace BonakMarket.Search.Elasticsearch.Search.Synonyms;

internal static class SynonymPolicy
{
    internal const int MaxJsonLength = 65536;
    internal const int MaxRules = 128;
    internal const int MaxTargets = 4;
    internal const int MaxTermLength = 80;
    private const int MaxWords = 6;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 8,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    // Store a single versioned value; no analyzer reload or index migration.
    internal sealed record Document(int StoreId, int LanguageId, long Revision, bool Enabled, SynonymRule[] Rules);

    internal static bool TryNormalize(string input, out string key)
    {
        key = null;
        if (string.IsNullOrWhiteSpace(input) || input.Length > MaxTermLength)
            return false;

        var text = input.NormalizePersianText();
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTermLength ||
            !text.All(c => char.IsLetter(c) || char.IsWhiteSpace(c) ||
                c == '\u200C' || c is >= '\u064B' and <= '\u065F' or '\u0670'))
            return false;

        var words = text.Replace('\u200C', ' ').Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Length > MaxWords)
            return false;

        // Reuse the same compact canonicalization as exact product-name search.
        var normalized = text.NormalizePersianSearch().ToLowerInvariant();
        if (normalized.Length < 2 || normalized.Length > MaxTermLength || !normalized.All(char.IsLetter))
            return false;

        key = normalized;
        return true;
    }

    internal static bool TryValidate(Document document, int storeId, int languageId, out SynonymSnapshot snapshot)
    {
        snapshot = null;
        if (document == null || storeId <= 0 || languageId <= 0 ||
            document.StoreId != storeId || document.LanguageId != languageId ||
            document.Revision <= 0 || document.Rules == null || document.Rules.Length > MaxRules ||
            (document.Enabled && document.Rules.Length == 0))
            return false;

        var rules = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var rule in document.Rules)
        {
            if (rule == null || !TryNormalize(rule.Source, out var source) ||
                rule.Targets == null || rule.Targets.Length == 0 || rule.Targets.Length > MaxTargets ||
                rules.ContainsKey(source))
                return false;

            var keys = new HashSet<string>(StringComparer.Ordinal) { source };
            var targets = new List<string>(rule.Targets.Length);
            foreach (var target in rule.Targets)
            {
                if (!TryNormalize(target, out var key) || !keys.Add(key))
                    return false;

                targets.Add(target.NormalizePersianText());
            }
            rules.Add(source, targets.ToArray());
        }

        snapshot = new SynonymSnapshot(storeId, languageId, document.Revision, document.Enabled, rules);
        return true;
    }

    internal static bool TryRead(string json, int storeId, int languageId, out SynonymSnapshot snapshot)
    {
        snapshot = null;
        if (storeId <= 0 || languageId <= 0)
            return false;

        if (json == null)
        {
            // A missing setting is explicitly disabled, never a global fallback.
            snapshot = new SynonymSnapshot(storeId, languageId, 0, false, new(StringComparer.Ordinal));
            return true;
        }

        if (json.Length == 0 || json.Length > MaxJsonLength)
            return false;

        try
        {
            // Reject duplicate and missing JSON properties instead of silently
            // accepting serializer defaults or last-property-wins semantics.
            using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            if (!HasExactProperties(parsed.RootElement, "storeId", "languageId", "revision", "enabled", "rules"))
                return false;
            var ruleElements = parsed.RootElement.GetProperty("rules");
            if (ruleElements.ValueKind != JsonValueKind.Array || ruleElements.GetArrayLength() > MaxRules)
                return false;
            foreach (var rule in ruleElements.EnumerateArray())
                if (!HasExactProperties(rule, "source", "targets"))
                    return false;

            return TryValidate(JsonSerializer.Deserialize<Document>(json, Options), storeId, languageId, out snapshot);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static string Serialize(Document document) => JsonSerializer.Serialize(document, Options);

    private static bool HasExactProperties(JsonElement element, params string[] properties)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return false;
        var remaining = new HashSet<string>(properties, StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
            if (!remaining.Remove(property.Name))
                return false;
        return remaining.Count == 0;
    }
}
