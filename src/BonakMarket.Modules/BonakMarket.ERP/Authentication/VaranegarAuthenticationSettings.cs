using System.Globalization;
using System.Text.Json.Serialization;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Authentication;

/// <summary>Non-secret settings for the Varanegar login endpoint.</summary>
public sealed class VaranegarAuthenticationSettings
{
    public string LoginPath { get; set; } = "api/auth/login";
    public string AuthorizationScheme { get; set; } = "Bearer";

    /// <summary>Whether to request an extended login session.</summary>
    public bool RememberMe { get; set; }

    /// <summary>The fiscal year of this ERP connection.</summary>
    public int? AccYear { get; set; }

    /// <summary>The distribution center of this ERP connection.</summary>
    public int? CenterId { get; set; }

    // Retain the old JSON keys so previously saved connection settings still deserialize.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string UsernameField { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string PasswordField { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string FiscalYearField { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string FiscalYear { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string DistributionCenterField { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string DistributionCenterId { get; set; }

    internal int? GetAccYear() => ResolveNumber(AccYear, FiscalYear);
    internal int? GetCenterId() => ResolveNumber(CenterId, DistributionCenterId);

    private static int? ResolveNumber(int? value, string legacyValue)
    {
        if (!string.IsNullOrWhiteSpace(legacyValue))
        {
            if (!int.TryParse(legacyValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ||
                (value.HasValue && value.Value != parsed))
            {
                throw new ErpIntegrationException("invalid_login_context");
            }

            value = parsed;
        }

        if (value is <= 0)
        {
            throw new ErpIntegrationException("invalid_login_context");
        }

        return value;
    }
}
