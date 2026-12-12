namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Bounds shared by domain validation, persistence and delivery adapters.</summary>
public static class ShoppingListLimits
{
    public const int MaxNameLength = 100;
    public const int MaxLists = 50;
    public const int MaxItems = 200;
    public const int MaxQuantity = 1000;
    public const int MaxVariants = 30;
    public const int MaxPageNumber = 10000;
    public const int MaxPageSize = 100;
    public const int MaxSelectionLength = 2400;
    public const int FingerprintLength = 64;
}
