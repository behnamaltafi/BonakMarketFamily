using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Authentication;

/// <summary>The JSON contract of the Varanegar login endpoint.</summary>
internal sealed class VaranegarLoginRequest
{
    [JsonPropertyName("username")]
    public string Username { get; init; }

    [JsonPropertyName("password")]
    public string Password { get; init; }

    [JsonPropertyName("rememberMe")]
    public bool RememberMe { get; init; }

    [JsonPropertyName("accYear")]
    public int AccYear { get; init; }

    [JsonPropertyName("centerId")]
    public int CenterId { get; init; }
}
