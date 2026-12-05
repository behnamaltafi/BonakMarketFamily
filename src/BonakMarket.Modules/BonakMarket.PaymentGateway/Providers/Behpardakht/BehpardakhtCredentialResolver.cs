using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Resolves only the exact original terminal configuration of an attempt.</summary>
internal sealed class BehpardakhtCredentialResolver(
    BehpardakhtConfigurationService configurations, IDataProtectionProvider protection)
{
    internal async Task<BehpardakhtCredentials> ResolveAsync(PaymentAttempt attempt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.ProviderSystemName != BehpardakhtProvider.SystemName || attempt.StoreId <= 0)
        {
            throw new InvalidOperationException("Invalid payment provider or store.");
        }

        var state = await configurations.CredentialStore.ReadAsync(attempt.StoreId, ct);
        if (state.AccountId != attempt.MerchantAccountId ||
            state.ConfigurationId != attempt.MerchantConfigurationId ||
            string.IsNullOrWhiteSpace(state.Ciphertext))
        {
            throw new InvalidOperationException("Original terminal configuration is not available.");
        }

        var clear = BehpardakhtCredentialProtection.ForConfiguration(protection, attempt.StoreId,
            state.AccountId, state.ConfigurationId).Unprotect(state.Ciphertext);
        return BehpardakhtCredentialProtection.Parse(clear) ??
            throw new InvalidOperationException("Invalid terminal configuration.");
    }
}
