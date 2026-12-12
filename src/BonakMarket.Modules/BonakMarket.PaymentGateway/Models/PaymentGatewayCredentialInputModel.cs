using System;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Write-only input for a single provider form. The selected store is rechecked on POST.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.Fields.")]
public sealed class PaymentGatewayCredentialInputModel : ModelBase
{
    [LocalizedDisplay("*StoreId")]
    public int StoreId { get; set; }
    [LocalizedDisplay("*ExpectedConfigurationId")]
    public Guid ExpectedConfigurationId { get; set; }
    [LocalizedDisplay("*Credential")]
    public string Credential { get; set; }
    [LocalizedDisplay("*TerminalId")]
    public long TerminalId { get; set; }
    [LocalizedDisplay("*MerchantUserName")]
    public string MerchantUserName { get; set; }
    [LocalizedDisplay("*StandardSaleAmountConfirmed")]
    public bool StandardSaleAmountConfirmed { get; set; }
    [LocalizedDisplay("*RefundContractConfirmed")]
    public bool RefundContractConfirmed { get; set; }
}
