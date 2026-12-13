#nullable enable
using System.Text.Json.Serialization;
namespace BonakMarket.StorefrontApi.Models;

public sealed record ProductQuoteDto(int ProductId, int Quantity, bool IsValid, string? Code,
    ProductQuotePricingDto? Pricing, IReadOnlyList<string> Warnings, bool RequiresCartValidation)
{
    /// <summary>Persian display messages corresponding to warnings, in the same order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? WarningMessages { get; init; }

    /// <summary>Persian display message for the stable code.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; init; }
}
