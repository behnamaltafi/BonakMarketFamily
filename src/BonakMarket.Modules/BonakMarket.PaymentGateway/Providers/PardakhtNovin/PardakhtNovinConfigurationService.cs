using System;
using System.Threading;
using System.Threading.Tasks;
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

    internal async Task<PardakhtNovinSettings> ReadAsync(int storeId, CancellationToken cancellationToken)
        => Materialize(await CredentialStore.ReadAsync(storeId, cancellationToken));

    internal Task<bool> HasPaymentHistoryAsync(int storeId, CancellationToken cancellationToken)
        => CredentialStore.HasPaymentHistoryAsync(storeId, cancellationToken);

    internal Task<bool> HasOtherStoreConfigurationAsync(int storeId, CancellationToken cancellationToken)
        => CredentialStore.HasOtherStoreConfigurationAsync(storeId, cancellationToken);

    internal bool IsConfigured(PardakhtNovinSettings config, int storeId)
        => CredentialStore.IsConfigured(new(config.MerchantAccountId, config.MerchantConfigurationId,
            config.EncryptedCorporationPin), storeId);

    internal Task<MerchantConfigurationStatus> SaveAsync(int storeId, Guid expectedConfigurationId,
        string newPin, CancellationToken cancellationToken)
        => CredentialStore.SaveAsync(storeId, expectedConfigurationId, newPin, cancellationToken);
}
