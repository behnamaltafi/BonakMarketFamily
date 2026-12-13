#nullable enable
using System.Text.Json.Serialization;
namespace BonakMarket.StorefrontApi.Models;

public sealed record CheckoutReadinessDto(bool CanStart, string[] Blockers, bool ShippingRequired,
    int? DefaultBillingAddressId, int? DefaultShippingAddressId, string BrowserCheckoutUrl, bool RequiresBrowserSession)
{
    /// <summary>Persian display messages corresponding to the stable blocker codes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? BlockerMessages { get; init; }
}
