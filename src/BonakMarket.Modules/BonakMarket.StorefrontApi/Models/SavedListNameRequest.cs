#nullable enable

using System.ComponentModel.DataAnnotations;
using BonakMarket.Core.Checkout.ShoppingLists;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Creates or renames a private list.</summary>
public sealed class SavedListNameRequest
{
    /// <summary>Customer-visible list name.</summary>
    [Required, StringLength(ShoppingListLimits.MaxNameLength)]
    public string Name { get; set; } = string.Empty;
}
