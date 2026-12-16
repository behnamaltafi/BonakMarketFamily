#nullable enable

using System.Text.Json.Serialization;

namespace BonakMarket.Identity.Models;

/// <summary>A field-specific validation issue for either customer API.</summary>
internal sealed record CustomerFieldError(
    [property: JsonPropertyName("field")] string Field,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);
