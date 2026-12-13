#nullable enable
using System.Text.Json.Serialization;
namespace BonakMarket.StorefrontApi.Models;

public sealed record CartCheckoutDto(bool CanStart, bool ShippingRequired, IReadOnlyList<string> Blockers)
{
    /// <summary>Persian display messages corresponding to the stable blocker codes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? BlockerMessages { get; init; }
}
