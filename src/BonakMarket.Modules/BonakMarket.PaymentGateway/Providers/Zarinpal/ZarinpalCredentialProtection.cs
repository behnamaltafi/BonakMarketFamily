using System;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

internal static class ZarinpalCredentialProtection
{
    internal static bool IsValidMerchantId(string value)
        => value?.Length == 36 && Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty;

    internal static IDataProtector ForConfiguration(IDataProtectionProvider protection, int storeId,
        Guid accountId, Guid configurationId)
        => MerchantCredentialProtection.ForConfiguration(protection, "BonakMarket.PaymentGateway.Zarinpal.MerchantId.v1", storeId, accountId, configurationId);
}
