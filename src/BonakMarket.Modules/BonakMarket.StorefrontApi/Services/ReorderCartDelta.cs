using BonakMarket.Core.Checkout.Orders;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

// Native reorder has no result for individual items. Compare observed root quantities,
// not price or variant equality, and never retry or attempt a compensating cart write.
internal static class ReorderCartDelta
{
    internal static bool HasShortage(IEnumerable<OrderItem> ordered, IEnumerable<CartItemDto> before,
        IEnumerable<CartLineDto> after)
    {
        var original = before.Where(x => x.ParentItemId == null).GroupBy(x => x.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => (long)x.Quantity));
        var current = after.Where(x => x.ParentItemId == null).GroupBy(x => x.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => (long)x.Quantity));

        return ordered.GroupBy(x => x.ProductId).Any(g =>
            current.GetValueOrDefault(g.Key) - original.GetValueOrDefault(g.Key) < g.Sum(x => (long)x.Quantity));
    }
}
