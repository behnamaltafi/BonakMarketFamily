using BonakMarket.Collections;

namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Purchase plan details with a bounded page of selections.</summary>
public sealed record ShoppingListDetails(ShoppingListSummary Summary, IPagedList<ShoppingListItem> Items);
