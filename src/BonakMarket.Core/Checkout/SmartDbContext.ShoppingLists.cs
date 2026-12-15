using BonakMarket.Core.Checkout.ShoppingLists;

namespace BonakMarket.Core.Data;

public partial class SmartDbContext
{
    /// <summary>Private customer purchase plans.</summary>
    public DbSet<ShoppingList> ShoppingLists { get; set; }

    /// <summary>Selections belonging to customer purchase plans.</summary>
    public DbSet<ShoppingListItem> ShoppingListItems { get; set; }
}
