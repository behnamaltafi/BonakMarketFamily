#nullable enable

using System.Text.Json.Serialization;

namespace BonakMarket.Identity.Models;

public sealed record IdentityCodeResponse(
    [property: JsonPropertyName("code")] string Code);
