using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal sealed class PardakhtNovinCredentialResolver(
    PardakhtNovinConfigurationService configurations, IDataProtectionProvider protection)
{
    internal async Task<string> ResolveAsync(PaymentAttempt attempt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.ProviderSystemName != PardakhtNovinProvider.SystemName || attempt.StoreId <= 0)
        {
            throw new InvalidOperationException("Invalid payment provider or store.");
        }

        var config = await configurations.ReadAsync(attempt.StoreId, cancellationToken);
        if (config.MerchantAccountId != attempt.MerchantAccountId ||
            config.MerchantConfigurationId != attempt.MerchantConfigurationId ||
            string.IsNullOrWhiteSpace(config.EncryptedCorporationPin))
        {
            throw new InvalidOperationException("Original merchant configuration is not available.");
        }

        var pin = PardakhtNovinCredentialProtection.ForConfiguration(protection, attempt.StoreId,
            attempt.MerchantAccountId, attempt.MerchantConfigurationId).Unprotect(config.EncryptedCorporationPin);
        if (!PardakhtNovinCredentialProtection.IsValidPin(pin))
        {
            throw new InvalidOperationException("Invalid payment credential.");
        }

        return pin;
    }
}
