using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Resolves the immutable credential configuration of an existing intent.</summary>
internal sealed class ZarinpalCredentialResolver(
    ZarinpalConfigurationService configurations, IDataProtectionProvider protection)
{
    internal async Task<string> ResolveAsync(PaymentAttempt attempt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.ProviderSystemName != ZarinpalProvider.SystemName || attempt.StoreId <= 0)
        {
            throw new InvalidOperationException("Invalid payment provider or store.");
        }

        var state = await configurations.CredentialStore.ReadAsync(attempt.StoreId, ct);
        if (state.AccountId != attempt.MerchantAccountId ||
            state.ConfigurationId != attempt.MerchantConfigurationId ||
            string.IsNullOrWhiteSpace(state.Ciphertext))
        {
            throw new InvalidOperationException("Original merchant configuration is not available.");
        }

        var merchantId = ZarinpalCredentialProtection.ForConfiguration(protection, attempt.StoreId,
            state.AccountId, state.ConfigurationId).Unprotect(state.Ciphertext);
        return ZarinpalCredentialProtection.IsValidMerchantId(merchantId)
            ? merchantId : throw new InvalidOperationException("Invalid merchant configuration.");
    }
}
