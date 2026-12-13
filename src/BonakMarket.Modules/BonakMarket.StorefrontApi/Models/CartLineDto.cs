#nullable enable
using System.Text.Json.Serialization;
namespace BonakMarket.StorefrontApi.Models;

public sealed record CartLineDto(int Id, int ProductId, int Quantity, bool Active, int? ParentItemId,
    string? Name, string? Sku, string? ImageUrl, int? MinimumQuantity, int? MaximumQuantity,
    IReadOnlyList<int> AllowedQuantities, int? QuantityStep, string Availability,
    IReadOnlyList<CartVariantDto> Variants, CartLinePricingDto? Pricing,
    CartLineActionsDto AllowedActions, IReadOnlyList<string> Warnings)
{
    public int? MediaFileId { get; init; }
    public string? ThumbnailUrl { get; init; }
    public string? LargeImageUrl { get; init; }
    public string? OriginalImageUrl { get; init; }

    /// <summary>Persian display messages corresponding to warnings, in the same order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? WarningMessages { get; init; }
}
