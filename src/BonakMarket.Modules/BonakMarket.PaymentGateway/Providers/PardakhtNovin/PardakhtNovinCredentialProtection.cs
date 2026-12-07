using System;
using System.Globalization;
using Microsoft.AspNetCore.DataProtection;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal static class PardakhtNovinCredentialProtection
{
    internal static IDataProtector ForConfiguration(IDataProtectionProvider protection, int storeId,
        Guid accountId, Guid configurationId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (accountId == Guid.Empty || configurationId == Guid.Empty)
        {
            throw new ArgumentException("Merchant account and configuration version are required.");
        }

        return protection.CreateProtector("BonakMarket.PaymentGateway.PardakhtNovin.CorporationPin.v1",
            storeId.ToString(CultureInfo.InvariantCulture), accountId.ToString("N"), configurationId.ToString("N"));
    }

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
