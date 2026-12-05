using Microsoft.AspNetCore.DataProtection;
using BonakMarket.Core.Data;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Manages PNA credentials using native settings, with exact store and version binding.</summary>
public sealed class PardakhtNovinConfigurationService(SmartDbContext db, IDataProtectionProvider protection)
{
    internal MerchantCredentialStore CredentialStore { get; } = new(db, typeof(PardakhtNovinSettings),
        PardakhtNovinProvider.SystemName, nameof(PardakhtNovinSettings.EncryptedCorporationPin),
        (store, account, version) => PardakhtNovinCredentialProtection.ForConfiguration(protection, store, account, version),
        PardakhtNovinCredentialProtection.IsValidPin, Materialize);

    private static PardakhtNovinSettings Materialize(MerchantCredentialState state) => new()
    {
        MerchantAccountId = state.AccountId,
        MerchantConfigurationId = state.ConfigurationId,
        EncryptedCorporationPin = state.Ciphertext
    };
}
