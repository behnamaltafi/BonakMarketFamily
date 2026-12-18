using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace BonakMarket.Search.Elasticsearch.Search.Synonyms;

// Validated immutable policy. No recursive expansion or request-supplied rules.
internal sealed class SynonymSnapshot(int storeId, int languageId, long revision,
    bool enabled, Dictionary<string, string[]> rules)
{
    internal int StoreId { get; } = storeId;
    internal int LanguageId { get; } = languageId;
    internal long Revision { get; } = revision;
    internal bool Enabled { get; } = enabled;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _rules =
        new ReadOnlyDictionary<string, IReadOnlyList<string>>(rules.ToDictionary(
            x => x.Key, x => (IReadOnlyList<string>)Array.AsReadOnly(x.Value.ToArray()), StringComparer.Ordinal));

    internal IReadOnlyList<string> Expand(string term) =>
        Enabled && SynonymPolicy.TryNormalize(term, out var key) && _rules.TryGetValue(key, out var targets)
            ? targets
            : Array.Empty<string>();
}
