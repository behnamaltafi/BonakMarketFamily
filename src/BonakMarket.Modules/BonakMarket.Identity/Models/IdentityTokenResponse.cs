#nullable enable

using System.Text.Json.Serialization;

namespace BonakMarket.Identity.Models;

public sealed record IdentityTokenResponse(
    [property: JsonPropertyName("accessToken")] string AccessToken,
    [property: JsonPropertyName("refreshToken")] string RefreshToken,
    [property: JsonPropertyName("expiresIn")] int ExpiresIn,
    [property: JsonPropertyName("tokenType")] string TokenType);
