using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Authentication;

/// <summary>The access token and its absolute expiration time.</summary>
internal sealed class VaranegarLoginResponse
{
    public VaranegarLoginResponse()
    {
    }

    [JsonPropertyName("token")]
    public string Token { get; set; }

    [JsonPropertyName("expiresAt")]
    public DateTimeOffset? ExpiresAt { get; set; }
}
