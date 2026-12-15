#nullable enable
namespace BonakMarket.StorefrontApi.Models;

public sealed record OrderProductPreviewDto(int ProductId, string? Name, string? ImageUrl)
{
    public string? Sku { get; init; }
    public int? MediaFileId { get; init; }
    public string? ThumbnailUrl { get; init; }
    public string? LargeImageUrl { get; init; }
    public string? OriginalImageUrl { get; init; }
}
