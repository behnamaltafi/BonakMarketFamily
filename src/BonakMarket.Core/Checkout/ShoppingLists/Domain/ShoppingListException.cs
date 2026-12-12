namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Expected rejection of a shopping-list operation.</summary>
public sealed class ShoppingListException : Exception
{
    /// <summary>Creates a domain rejection with a stable reason.</summary>
    public ShoppingListException(ShoppingListError error) : base(error.ToString())
    {
        Error = error;
    }

    /// <summary>The stable reason for rejecting the operation.</summary>
    public ShoppingListError Error { get; }
}
