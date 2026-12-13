#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Public raster image and optional typed in-app destination. No arbitrary redirect URL.</summary>
public sealed record HomepageBannerDto(int MediaFileId, string ImageUrl, int? ProductId, int? CategoryId);
