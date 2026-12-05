using System;
using System.Globalization;
using System.Text.Json;
using System.Xml;
using Microsoft.AspNetCore.DataProtection;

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
                IsValidPart(credential.UserName) && IsValidPart(credential.Password) ? credential : null;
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
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (accountId == Guid.Empty || configurationId == Guid.Empty)
        {
            throw new ArgumentException("Merchant account and configuration version are required.");
        }

        return protection.CreateProtector("BonakMarket.PaymentGateway.Behpardakht.Credentials.v1",
            storeId.ToString(CultureInfo.InvariantCulture), accountId.ToString("N"), configurationId.ToString("N"));
    }
}
