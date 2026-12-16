namespace BonakMarket.Search.Elasticsearch.Models;

/// <summary>Non-secret background processing settings; live activation is not editable yet.</summary>
public sealed class SearchAdminSettingsModel
{
    public bool BuildProcessingEnabled { get; set; }
    public bool IncrementalProcessingEnabled { get; set; }
    public bool ChangeCaptureEnabled { get; set; }
    public bool ReconciliationEnabled { get; set; }
}
