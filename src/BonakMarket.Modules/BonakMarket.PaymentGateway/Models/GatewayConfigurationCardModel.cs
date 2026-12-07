using System;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Safe display-only configuration state for one online provider.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.Fields.")]
public sealed class GatewayConfigurationCardModel : ModelBase
{
    [LocalizedDisplay("*ProviderKey")]
    public string ProviderKey { get; set; }
    [LocalizedDisplay("*ProviderName")]
    public string ProviderNameResourceKey { get; set; }
    [LocalizedDisplay("*Credential")]
    public string CredentialResourceKey { get; set; }
    [LocalizedDisplay("*ExpectedConfigurationId")]
    public Guid ExpectedConfigurationId { get; set; }
    [LocalizedDisplay("*HasCredential")]
    public bool HasCredential { get; set; }
    [LocalizedDisplay("*CanSave")]
    public bool CanSave { get; set; }
    [LocalizedDisplay("*NativeEnabled")]
    public bool NativeEnabled { get; set; }
    [LocalizedDisplay("*Released")]
    public bool Released { get; set; }
    [LocalizedDisplay("*Status")]
    public string StatusResourceKey { get; set; }
}
