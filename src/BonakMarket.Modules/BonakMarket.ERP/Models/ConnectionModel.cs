using System.ComponentModel.DataAnnotations;
using BonakMarket.ERP.Domain;
using BonakMarket.Web.Modelling;

namespace BonakMarket.ERP.Models;

[LocalizedDisplay("Plugins.ERP.Fields.")]
public sealed class ConnectionModel
{
    public int Id { get; set; }
    public Guid ConfigurationVersion { get; set; }
    [LocalizedDisplay("*CompanyCode")]
    [Required, MaxLength(80)] public string CompanyCode { get; set; }
    [LocalizedDisplay("*SourceCode")]
    [Required, MaxLength(80)] public string SourceCode { get; set; }
    [LocalizedDisplay("*Code")]
    [Required, MaxLength(80)] public string Code { get; set; }
    [LocalizedDisplay("*Name")]
    [Required, MaxLength(150)] public string Name { get; set; }
    [LocalizedDisplay("*Provider")]
    [Required, MaxLength(80)] public string Provider { get; set; } = "Varanegar";
    [LocalizedDisplay("*BaseUrl")]
    [Required, MaxLength(500)] public string BaseUrl { get; set; }
    [LocalizedDisplay("*Enabled")]
    public bool Enabled { get; set; }
    [LocalizedDisplay("*TimeoutSeconds")]
    [Range(1, 120)] public int TimeoutSeconds { get; set; } = 30;
    [LocalizedDisplay("*AuthenticationType")]
    [Required, MaxLength(80)] public string AuthenticationType { get; set; } = "VaranegarLogin";
    [LocalizedDisplay("*ProviderSettingsJson")]
    [MaxLength(16000)] public string ProviderSettingsJson { get; set; }
    [LocalizedDisplay("*AuthenticationSettingsJson")]
    [MaxLength(8000)] public string AuthenticationSettingsJson { get; set; }
    [LocalizedDisplay("*NewUsername")]
    [MaxLength(400)] public string NewUsername { get; set; }
    [LocalizedDisplay("*NewPassword")]
    [MaxLength(2000)] public string NewPassword { get; set; }
    [LocalizedDisplay("*ClearCredentials")]
    public bool ClearCredentials { get; set; }
    public bool HasCredentials { get; set; }
    public bool LegacyLoginPayload { get; set; }
    public string[] Providers { get; set; } = [];
    public string[] AuthenticationTypes { get; set; } = [];
}
public sealed record ErpIndexModel(IReadOnlyList<ErpConnectionListItem> Connections, IReadOnlyList<ErpSyncRun> Runs);
public sealed record ErpConnectionListItem(int Id, string CompanyCode, string Code, string Name, string Provider, bool Enabled, string SourceCode);
public sealed record CatalogModel(int ConnectionId, int Skip, IReadOnlyList<ErpCatalogProduct> Rows, IReadOnlyList<ProductTemplateOption> Templates);
public sealed record ProductTemplateOption(int Id, string Name);
