namespace BonakMarket.Search.Elasticsearch.Security;

/// <summary>Tenant-wide privileges for optional search administration.</summary>
public static class ElasticsearchPermissions
{
    public const string Self = "elasticsearch";
    public const string Read = "elasticsearch.read";
    public const string Configure = "elasticsearch.configure";
    public const string Operate = "elasticsearch.operate";
}
