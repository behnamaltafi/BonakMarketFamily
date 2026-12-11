using System;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal static class PardakhtNovinCredentialProtection
{
    internal static IDataProtector ForConfiguration(IDataProtectionProvider protection, int storeId,
        Guid accountId, Guid configurationId)
        => MerchantCredentialProtection.ForConfiguration(protection, "BonakMarket.PaymentGateway.PardakhtNovin.CorporationPin.v1", storeId, accountId, configurationId);

    internal static bool IsValidPin(string pin)
        => !string.IsNullOrWhiteSpace(pin) && pin.Length <= 1024 &&
            string.Equals(pin, pin.Trim(), StringComparison.Ordinal) && !ContainsControlCharacter(pin);

    private static bool ContainsControlCharacter(string value)
    {
        foreach (char character in value)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }
}
