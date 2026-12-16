namespace BonakMarket.Search.Elasticsearch.Search.Synonyms;

// Directional whole-term expansion. Reciprocal aliases require explicit rules.
internal sealed record SynonymRule(string Source, string[] Targets);
