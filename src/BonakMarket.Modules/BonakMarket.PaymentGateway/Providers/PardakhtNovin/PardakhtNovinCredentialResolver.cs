using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.Core.Configuration;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal sealed class PardakhtNovinCredentialResolver(ISettingFactory settings, IDataProtectionProvider protection)
{
    internal async Task<string> ResolveAsync(PaymentAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.ProviderSystemName != PardakhtNovinProvider.SystemName || attempt.StoreId <= 0)
        {
            throw new InvalidOperationException("Invalid payment provider or store.");
        }

        var config = await settings.LoadSettingsAsync<PardakhtNovinSettings>(attempt.StoreId);
        if (config.MerchantAccountId != attempt.MerchantAccountId ||
            config.MerchantConfigurationId != attempt.MerchantConfigurationId ||
            string.IsNullOrWhiteSpace(config.EncryptedCorporationPin))
        {
            throw new InvalidOperationException("Original merchant configuration is not available.");
        }

        // Do not fall back to another merchant or a replacement credential on an existing intent.
        return protection.CreateProtector("BonakMarket.PaymentGateway.PardakhtNovin.CorporationPin.v1",
            attempt.StoreId.ToString(CultureInfo.InvariantCulture), attempt.MerchantAccountId.ToString("N"),
            attempt.MerchantConfigurationId.ToString("N")).Unprotect(config.EncryptedCorporationPin);
    }
}
