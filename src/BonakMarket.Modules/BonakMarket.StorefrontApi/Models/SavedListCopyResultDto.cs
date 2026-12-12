#nullable enable

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Non-atomic copy outcome. A rejected line stops further cart writes; reload the cart after a partial result.</summary>
public sealed record SavedListCopyResultDto(string Status, IReadOnlyList<SavedListCopyLineDto> Items, CartStateDto? Cart,
    bool ReloadCartRequired);
