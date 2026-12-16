using BonakMarket.Core.Checkout.ShoppingLists;

namespace BonakMarket.Messaging.Services;

internal sealed record ShoppingListNotificationCandidate(ShoppingListItem Item, ShoppingList List,
    Guid? Revision, DateTime DueUtc);
