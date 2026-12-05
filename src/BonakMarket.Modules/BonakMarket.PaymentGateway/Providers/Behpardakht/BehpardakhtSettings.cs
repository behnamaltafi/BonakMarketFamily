using System;
using BonakMarket.Core.Configuration;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Native store-specific credential settings. Terminal credentials are stored encrypted.</summary>
public sealed class BehpardakhtSettings : ISettings
{
    public Guid MerchantAccountId { get; set; }
    public Guid MerchantConfigurationId { get; set; }
    public string EncryptedCredentials { get; set; }
}
