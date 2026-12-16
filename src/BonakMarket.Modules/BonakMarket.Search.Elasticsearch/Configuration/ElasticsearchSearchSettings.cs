using BonakMarket.Core.Configuration;

namespace BonakMarket.Search.Elasticsearch.Configuration;

/// <summary>Global, non-secret operational settings for the optional search provider.</summary>
public sealed class ElasticsearchSearchSettings : ISettings
{
    /// <summary>Allows the provider to be considered when its index is independently verified ready.</summary>
    public bool Enabled { get; set; }
}
