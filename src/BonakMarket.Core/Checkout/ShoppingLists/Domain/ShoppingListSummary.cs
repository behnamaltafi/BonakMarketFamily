namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>A customer purchase plan and its number of distinct selections.</summary>
public sealed record ShoppingListSummary(int Id, string Name, int ItemCount, DateTime CreatedOnUtc, DateTime UpdatedOnUtc);
