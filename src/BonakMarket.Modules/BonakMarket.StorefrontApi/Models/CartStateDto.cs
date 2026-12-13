#nullable enable
using System.Text.Json.Serialization;
namespace BonakMarket.StorefrontApi.Models;

public sealed record CartStateDto(string Revision, IReadOnlyList<CartLineDto> Items, CartSummaryDto Summary,
    string? AppliedCoupon, IReadOnlyList<CartGiftCardDto> AppliedGiftCards, bool UseRewardPoints,
    CartCheckoutDto Checkout, IReadOnlyList<string> Warnings)
{
    public string CartType { get; init; } = "customer";

    /// <summary>Persian display messages corresponding to warnings, in the same order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? WarningMessages { get; init; }
}
