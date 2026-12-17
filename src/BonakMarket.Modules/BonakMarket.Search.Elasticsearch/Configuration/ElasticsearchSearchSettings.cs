using BonakMarket.Core.Configuration;

namespace BonakMarket.Search.Elasticsearch.Configuration;

/// <summary>Global, non-secret operational settings for the optional search provider.</summary>
public sealed class ElasticsearchSearchSettings : ISettings
{
    /// <summary>Allows the provider to be considered when its index is independently verified ready.</summary>
    public bool Enabled { get; set; }

    /// <summary>Allows scheduled processing of an explicitly reserved inactive baseline.</summary>
    public bool BuildProcessingEnabled { get; set; }

    /// <summary>Allows scheduled dirty-product catch-up for an inactive scanned generation.</summary>
    public bool IncrementalProcessingEnabled { get; set; }

    /// <summary>Opt-in capture of supported tracked catalog changes into the native durable outbox.</summary>
    public bool ChangeCaptureEnabled { get; set; }

    /// <summary>Allows bounded reconciliation sweeps within the opted-in incremental task.</summary>
    public bool ReconciliationEnabled { get; set; }
}
