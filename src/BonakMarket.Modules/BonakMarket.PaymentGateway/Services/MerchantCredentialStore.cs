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

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Shared credential policy over native settings; provider-specific keys and protection purposes stay separate.</summary>
internal sealed class MerchantCredentialStore(
    SmartDbContext db, Type settingsType, string providerSystemName, string secretProperty,
    Func<int, Guid, Guid, IDataProtector> protector, Func<string, bool> validate,
    Func<MerchantCredentialState, ISettings> materialize)
{
    private string Prefix => settingsType.Name + ".";

    internal async Task<MerchantCredentialState> ReadAsync(int storeId, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        var rows = await db.Settings.AsNoTracking().ApplyClassFilter(settingsType, storeId, false).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return new(Guid.Empty, Guid.Empty, null);
        }

        if (rows.Count != 3 || rows.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3)
        {
            throw new InvalidOperationException("Invalid merchant configuration.");
        }

        string Value(string name) => rows.SingleOrDefault(x =>
            string.Equals(x.Name, Prefix + name, StringComparison.OrdinalIgnoreCase))?.Value;

        if (!Guid.TryParse(Value("MerchantAccountId"), out var accountId) ||
            !Guid.TryParse(Value("MerchantConfigurationId"), out var configurationId) ||
            accountId == Guid.Empty || configurationId == Guid.Empty ||
            string.IsNullOrWhiteSpace(Value(secretProperty)))
        {
            throw new InvalidOperationException("Invalid merchant configuration.");
        }

        return new(accountId, configurationId, Value(secretProperty));
    }

    internal Task<bool> HasPaymentHistoryAsync(int storeId, CancellationToken ct)
        => db.Set<PaymentAttempt>().AsNoTracking().AnyAsync(x =>
            x.StoreId == storeId && x.ProviderSystemName == providerSystemName, ct);

    internal Task<bool> HasOtherStoreConfigurationAsync(int storeId, CancellationToken ct)
        => db.Settings.AsNoTracking().AnyAsync(x => x.StoreId != storeId && x.Name.StartsWith(Prefix), ct);

    internal bool IsConfigured(MerchantCredentialState state, int storeId)
    {
        if (state.AccountId == Guid.Empty || state.ConfigurationId == Guid.Empty ||
            string.IsNullOrWhiteSpace(state.Ciphertext))
        {
            return false;
        }

        try
        {
            return validate(protector(storeId, state.AccountId, state.ConfigurationId).Unprotect(state.Ciphertext));
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    internal async Task<string> ResolveAsync(PaymentAttempt attempt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.ProviderSystemName != providerSystemName || attempt.StoreId <= 0)
        {
            throw new InvalidOperationException("Invalid payment provider or store.");
        }

        var state = await ReadAsync(attempt.StoreId, ct);
        if (state.AccountId != attempt.MerchantAccountId ||
            state.ConfigurationId != attempt.MerchantConfigurationId ||
            string.IsNullOrWhiteSpace(state.Ciphertext))
        {
            throw new InvalidOperationException("Original merchant configuration is not available.");
        }

        var value = protector(attempt.StoreId, state.AccountId, state.ConfigurationId).Unprotect(state.Ciphertext);
        return validate(value) ? value : throw new InvalidOperationException("Invalid merchant configuration.");
    }

    internal async Task<MerchantConfigurationStatus> SaveAsync(int storeId, Guid expectedConfigurationId,
        string credential, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (db.DataProvider.ProviderType != DbSystemType.SqlServer)
        {
            return MerchantConfigurationStatus.UnsupportedDatabase;
        }

        if (!validate(credential))
        {
            return MerchantConfigurationStatus.InvalidCredential;
        }

        // Match native payment reservation isolation. Do not retain a transaction across HTTP.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        MerchantCredentialState existing;
        try
        {
            existing = await ReadAsync(storeId, ct);
        }
        catch (InvalidOperationException)
        {
            return MerchantConfigurationStatus.InvalidConfiguration;
        }

        if (existing.ConfigurationId != expectedConfigurationId)
        {
            return MerchantConfigurationStatus.StaleConfiguration;
        }

        if (await HasPaymentHistoryAsync(storeId, ct))
        {
            return MerchantConfigurationStatus.PaymentHistoryExists;
        }

        // Independent per-provider constraint; two different providers may coexist in one store.
        if (await HasOtherStoreConfigurationAsync(storeId, ct))
        {
            return MerchantConfigurationStatus.OtherStoreConfigured;
        }

        var accountId = existing.AccountId == Guid.Empty ? Guid.NewGuid() : existing.AccountId;
        var configurationId = Guid.NewGuid();
        var candidate = new MerchantCredentialState(accountId, configurationId,
            protector(storeId, accountId, configurationId).Protect(credential));

        await SettingFactory.SaveSettingsAsync(db, materialize(candidate), true, storeId);
        if (await ReadAsync(storeId, ct) != candidate)
        {
            throw new InvalidOperationException("Merchant configuration was not persisted in the current transaction.");
        }

        await transaction.CommitAsync(ct);
        return MerchantConfigurationStatus.Saved;
    }
}
