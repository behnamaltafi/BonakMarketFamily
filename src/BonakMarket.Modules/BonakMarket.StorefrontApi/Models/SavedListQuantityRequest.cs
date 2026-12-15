using System.ComponentModel.DataAnnotations;
using BonakMarket.Core.Checkout.ShoppingLists;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Sets the desired quantity without changing the saved selection.</summary>
public sealed class SavedListQuantityRequest
{
    /// <summary>Quantity in the native sale unit.</summary>
    [Range(1, ShoppingListLimits.MaxQuantity)]
    public int Quantity { get; set; }
}
