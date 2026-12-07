using System;
using BonakMarket.Core.Configuration;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Native store-specific credential settings. Merchant ID is stored encrypted.</summary>
public sealed class ZarinpalSettings : ISettings
{
    public Guid MerchantAccountId { get; set; }
    public Guid MerchantConfigurationId { get; set; }
    public string EncryptedMerchantId { get; set; }
}
