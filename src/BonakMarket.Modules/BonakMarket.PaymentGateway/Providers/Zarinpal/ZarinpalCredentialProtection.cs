using System;
using System.Globalization;
using Microsoft.AspNetCore.DataProtection;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

internal static class ZarinpalCredentialProtection
{
    internal static bool IsValidMerchantId(string value)
        => value?.Length == 36 && Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty;

    internal static IDataProtector ForConfiguration(IDataProtectionProvider protection, int storeId,
        Guid accountId, Guid configurationId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (accountId == Guid.Empty || configurationId == Guid.Empty)
        {
            throw new ArgumentException("Merchant account and configuration version are required.");
        }

        return protection.CreateProtector("BonakMarket.PaymentGateway.Zarinpal.MerchantId.v1",
            storeId.ToString(CultureInfo.InvariantCulture), accountId.ToString("N"), configurationId.ToString("N"));
    }
}
