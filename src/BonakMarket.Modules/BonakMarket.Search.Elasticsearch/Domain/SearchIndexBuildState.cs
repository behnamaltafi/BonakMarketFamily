namespace BonakMarket.Search.Elasticsearch.Domain;

/// <summary>Lifecycle of an inactive baseline generation.</summary>
public enum SearchIndexBuildState
{
    Provisioning = 0,
    Scanning = 1,
    ScanComplete = 2,
    ProvisioningFailed = 3,
    Cancelled = 4
}
