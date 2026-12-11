#nullable enable
namespace BonakMarket.StorefrontApi.Models;

public sealed record CartTransferDto(CartStateDto Cart, WishlistStateDto Wishlist)
{
    /// <summary>Whether the original line was removed by the native transfer policy.</summary>
    public bool SourceRemoved { get; init; }
}
