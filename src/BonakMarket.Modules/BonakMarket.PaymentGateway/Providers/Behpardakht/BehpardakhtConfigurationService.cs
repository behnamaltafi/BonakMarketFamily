using System;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.Core.Data;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Shares the native merchant persistence and history guards with the PNA provider.</summary>
public sealed class BehpardakhtConfigurationService(SmartDbContext db, IDataProtectionProvider protection)
{
    internal MerchantCredentialStore CredentialStore { get; } = new(db, typeof(BehpardakhtSettings),
        BehpardakhtProvider.SystemName, nameof(BehpardakhtSettings.EncryptedCredentials),
        (store, account, version) => BehpardakhtCredentialProtection.ForConfiguration(protection, store, account, version),
        BehpardakhtCredentialProtection.IsValidCredentials, state => new BehpardakhtSettings
        {
            MerchantAccountId = state.AccountId,
            MerchantConfigurationId = state.ConfigurationId,
            EncryptedCredentials = state.Ciphertext
        });
}
