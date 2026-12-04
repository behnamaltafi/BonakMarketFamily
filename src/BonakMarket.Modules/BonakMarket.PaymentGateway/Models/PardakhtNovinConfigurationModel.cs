using System;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Write-only credential entry and safe configuration metadata.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.Fields.")]
public sealed class PardakhtNovinConfigurationModel : ModelBase
{
    [LocalizedDisplay("*NewCorporationPin")]
    public string NewCorporationPin { get; set; }

    [LocalizedDisplay("*StoreId")]
    public int StoreId { get; set; }

    [LocalizedDisplay("*ExpectedConfigurationId")]
    public Guid ExpectedConfigurationId { get; set; }

    [BindNever, LocalizedDisplay("*StoreName")]
    public string StoreName { get; set; }

    [BindNever, LocalizedDisplay("*HasCredential")]
    public bool HasCredential { get; set; }

    [BindNever, LocalizedDisplay("*CanSave")]
    public bool CanSave { get; set; }

    [BindNever, LocalizedDisplay("*Status")]
    public string StatusResourceKey { get; set; }
}
