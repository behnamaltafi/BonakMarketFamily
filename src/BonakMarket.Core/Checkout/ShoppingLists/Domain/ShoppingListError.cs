namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Expected shopping-list failures, independent of HTTP.</summary>
public enum ShoppingListError
{
    AccessDenied,
    NotFound,
    ProductUnavailable,
    InvalidName,
    InvalidQuantity,
    InvalidSelection,
    DuplicateName,
    ListLimitReached,
    ItemLimitReached,
    Conflict
}
