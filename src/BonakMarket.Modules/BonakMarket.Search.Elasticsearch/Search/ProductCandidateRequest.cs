using BonakMarket.Core.Search;

namespace BonakMarket.Search.Elasticsearch.Search;

// Internal smart-mode prototype only. The future adapter must derive the
// allowlisted fields from native settings and explicitly opt in to smart matching.
internal sealed record ProductCandidateRequest(string Term, int LanguageId, SearchMode NativeMode,
    bool IncludeSku, bool IncludeDescription, bool IncludeOtherIdentifiers, bool Autocomplete, int StoreId = 0);
