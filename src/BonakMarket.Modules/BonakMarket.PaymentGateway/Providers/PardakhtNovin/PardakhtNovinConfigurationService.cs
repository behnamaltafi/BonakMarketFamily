using System;
using System.Data;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Data;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Manages PNA credentials using native settings, with exact store and version binding.</summary>
public sealed class PardakhtNovinConfigurationService(SmartDbContext db, IDataProtectionProvider protection)
{
    private const string Prefix = nameof(PardakhtNovinSettings) + ".";

    // Credentials must not use native global fallback or cached setting snapshots.
    internal async Task<PardakhtNovinSettings> ReadAsync(int storeId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);

        var rows = await db.Settings.AsNoTracking()
            .ApplyClassFilter(typeof(PardakhtNovinSettings), storeId, false)
            .ToListAsync(cancellationToken);

        if (rows.Count == 0)
        {
            return new PardakhtNovinSettings();
        }

        // Settings are separate native rows. Reject duplicate or incomplete records.
        if (rows.Count != 3 || rows.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3)
        {
            throw new InvalidOperationException("Invalid PNA merchant configuration.");
        }

        string Value(string name) => rows.SingleOrDefault(x =>
            string.Equals(x.Name, Prefix + name, StringComparison.OrdinalIgnoreCase))?.Value;

        if (!Guid.TryParse(Value(nameof(PardakhtNovinSettings.MerchantAccountId)), out var accountId) ||
            !Guid.TryParse(Value(nameof(PardakhtNovinSettings.MerchantConfigurationId)), out var configurationId) ||
            accountId == Guid.Empty || configurationId == Guid.Empty ||
            string.IsNullOrWhiteSpace(Value(nameof(PardakhtNovinSettings.EncryptedCorporationPin))))
        {
            throw new InvalidOperationException("Invalid PNA merchant configuration.");
        }

        return new PardakhtNovinSettings
        {
            MerchantAccountId = accountId,
            MerchantConfigurationId = configurationId,
            EncryptedCorporationPin = Value(nameof(PardakhtNovinSettings.EncryptedCorporationPin))
        };
    }

    internal async Task<bool> HasPaymentHistoryAsync(int storeId, CancellationToken cancellationToken)
        => await db.Set<PaymentAttempt>().AsNoTracking()
            .AnyAsync(x => x.StoreId == storeId && x.ProviderSystemName == PardakhtNovinProvider.SystemName,
                cancellationToken);

    internal Task<bool> HasOtherStoreConfigurationAsync(int storeId, CancellationToken cancellationToken)
        => db.Settings.AsNoTracking().AnyAsync(x => x.StoreId != storeId && x.Name.StartsWith(Prefix),
            cancellationToken);

    internal bool IsConfigured(PardakhtNovinSettings config, int storeId)
    {
        if (config.MerchantAccountId == Guid.Empty || config.MerchantConfigurationId == Guid.Empty ||
            string.IsNullOrWhiteSpace(config.EncryptedCorporationPin))
        {
            return false;
        }

        try
        {
            var pin = PardakhtNovinCredentialProtection.ForConfiguration(protection, storeId,
                config.MerchantAccountId, config.MerchantConfigurationId).Unprotect(config.EncryptedCorporationPin);
            return PardakhtNovinCredentialProtection.IsValidPin(pin);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    internal async Task<PardakhtNovinConfigurationStatus> SaveAsync(int storeId, Guid expectedConfigurationId,
        string newPin, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (db.DataProvider.ProviderType != DbSystemType.SqlServer)
        {
            return PardakhtNovinConfigurationStatus.UnsupportedDatabase;
        }

        if (!PardakhtNovinCredentialProtection.IsValidPin(newPin))
        {
            return PardakhtNovinConfigurationStatus.InvalidCredential;
        }

        // Serialize with future payment intent creation and concurrent admin writes.
        // Never hold this transaction while calling the bank.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        PardakhtNovinSettings existing;
        try
        {
            existing = await ReadAsync(storeId, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            return PardakhtNovinConfigurationStatus.InvalidConfiguration;
        }

        if (existing.MerchantConfigurationId != expectedConfigurationId)
        {
            return PardakhtNovinConfigurationStatus.StaleConfiguration;
        }

        if (await HasPaymentHistoryAsync(storeId, cancellationToken))
        {
            return PardakhtNovinConfigurationStatus.PaymentHistoryExists;
        }

        // Until stable cross-store terminal identity and historical credential retention
        // are designed, one merchant account is permitted per installation.
        if (await HasOtherStoreConfigurationAsync(storeId, cancellationToken))
        {
            return PardakhtNovinConfigurationStatus.OtherStoreConfigured;
        }

        var accountId = existing.MerchantAccountId == Guid.Empty ? Guid.NewGuid() : existing.MerchantAccountId;
        var configurationId = Guid.NewGuid();
        var candidate = new PardakhtNovinSettings
        {
            MerchantAccountId = accountId,
            MerchantConfigurationId = configurationId,
            EncryptedCorporationPin = PardakhtNovinCredentialProtection.ForConfiguration(protection, storeId,
                accountId, configurationId).Protect(newPin)
        };

        // Native settings persistence and hooks. Only ciphertext reaches the native
        // settings entity. Do not mutate a cached ISettings object.
        await SettingFactory.SaveSettingsAsync(db, candidate, true, storeId);
        await transaction.CommitAsync(cancellationToken);

        return PardakhtNovinConfigurationStatus.Saved;
    }
}
