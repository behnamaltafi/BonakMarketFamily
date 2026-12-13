#nullable enable
using System.Text.Json.Serialization;
namespace BonakMarket.StorefrontApi.Models;

public sealed record WishlistStateDto(string Revision, IReadOnlyList<CartLineDto> Items, int ItemCount, int TotalQuantity,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Persian display messages corresponding to warnings, in the same order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? WarningMessages { get; init; }
}
