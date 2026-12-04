using System;
using BonakMarket.Core.Configuration;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Native store-scoped settings; ciphertext only, never a plaintext PIN.</summary>
public sealed class PardakhtNovinSettings : ISettings
{
    public Guid MerchantAccountId { get; set; }
    public Guid MerchantConfigurationId { get; set; }
    public string EncryptedCorporationPin { get; set; }
}
