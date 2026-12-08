using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace BonakMarket.ERP.Services;

/// <summary>Confidential, authenticated ERP metadata stored through the existing generic attribute mechanism.</summary>
public sealed class ErpProtectedMetadata(IDataProtectionProvider provider)
{
    internal const string SalesPurpose = "SalesEvidence";
    internal const string PricesPurpose = "ContractPrices";

    internal string Protect<T>(string purpose, int entityId, T value)
        => Protector(purpose, entityId).Protect(JsonSerializer.Serialize(value));

    internal T Read<T>(string purpose, int entityId, string value) where T : class
    {
        if (string.IsNullOrEmpty(value))
            throw new ErpIntegrationException("erp_metadata_unavailable");
        try
        {
            return JsonSerializer.Deserialize<T>(Protector(purpose, entityId).Unprotect(value))
                ?? throw new ErpIntegrationException("erp_metadata_unavailable");
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException or ArgumentException)
        {
            // Never disclose protected data, keys or cryptographic failure details.
            throw new ErpIntegrationException("erp_metadata_unavailable");
        }
    }

    private IDataProtector Protector(string purpose, int entityId)
        => provider.CreateProtector("BonakMarket.ERP.ProtectedMetadata.v1", purpose,
            entityId.ToString(CultureInfo.InvariantCulture));
}
