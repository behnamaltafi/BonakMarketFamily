using System;
using System.Globalization;
using Microsoft.AspNetCore.DataProtection;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Creates a protector for one provider purpose, store, merchant account and configuration version.</summary>
internal static class MerchantCredentialProtection
{
    internal static IDataProtector ForConfiguration(IDataProtectionProvider protection, string purpose, int storeId,
        Guid accountId, Guid configurationId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (accountId == Guid.Empty || configurationId == Guid.Empty)
        {
            throw new ArgumentException("Merchant account and configuration version are required.");
        }

        return protection.CreateProtector(purpose,
            storeId.ToString(CultureInfo.InvariantCulture), accountId.ToString("N"), configurationId.ToString("N"));
    }
}
