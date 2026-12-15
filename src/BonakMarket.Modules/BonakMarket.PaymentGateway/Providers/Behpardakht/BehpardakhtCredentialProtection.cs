using System;
using System.Text.Json;
using System.Xml;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

internal static class BehpardakhtCredentialProtection
{
    internal static bool IsValidCredentials(string value) => Parse(value) != null;

    internal static BehpardakhtCredentials Parse(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 4096)
        {
            return null;
        }
        try
        {
            var credential = JsonSerializer.Deserialize<BehpardakhtCredentials>(value);
            return credential != null && credential.TerminalId > 0 &&
                IsValidPart(credential.UserName) && IsValidPart(credential.Password) &&
                (!credential.RefundContractConfirmed || credential.StandardSaleAmountConfirmed) ? credential : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsValidPart(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 256 ||
            value != value.Trim() || System.Linq.Enumerable.Any(value, char.IsControl))
        {
            return false;
        }

        try
        {
            XmlConvert.VerifyXmlChars(value);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    internal static IDataProtector ForConfiguration(IDataProtectionProvider protection, int storeId,
        Guid accountId, Guid configurationId)
        => MerchantCredentialProtection.ForConfiguration(protection, "BonakMarket.PaymentGateway.Behpardakht.Credentials.v1", storeId, accountId, configurationId);
}
