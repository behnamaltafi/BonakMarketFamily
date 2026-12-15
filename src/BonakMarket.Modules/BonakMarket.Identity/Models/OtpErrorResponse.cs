#nullable enable

using System.Text.Json.Serialization;

namespace BonakMarket.Identity.Models;

public sealed record OtpErrorResponse(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("retryAfter"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RetryAfter = null);
