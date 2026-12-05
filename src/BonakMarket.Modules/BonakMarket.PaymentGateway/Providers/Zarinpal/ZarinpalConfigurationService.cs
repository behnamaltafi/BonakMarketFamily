using System;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.Core.Data;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Shares the native merchant persistence and history guards with the PNA provider.</summary>
public sealed class ZarinpalConfigurationService(SmartDbContext db, IDataProtectionProvider protection)
{
    internal MerchantCredentialStore CredentialStore { get; } = new(db, typeof(ZarinpalSettings),
        ZarinpalProvider.SystemName, nameof(ZarinpalSettings.EncryptedMerchantId),
        (store, account, version) => ZarinpalCredentialProtection.ForConfiguration(protection, store, account, version),
        ZarinpalCredentialProtection.IsValidMerchantId, state => new ZarinpalSettings
        {
            MerchantAccountId = state.AccountId,
            MerchantConfigurationId = state.ConfigurationId,
            EncryptedMerchantId = state.Ciphertext
        });
}
