#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

public sealed record ProductImageDto(int MediaFileId, string? Url)
{
    /// <summary>Gallery thumbnail using the native product thumbnail setting.</summary>
    public string? ThumbnailUrl { get; init; }
    /// <summary>Product-detail sized image.</summary>
    public string? LargeImageUrl { get; init; }
    /// <summary>Stored source image, which may have been resized on upload.</summary>
    public string? OriginalImageUrl { get; init; }
}
