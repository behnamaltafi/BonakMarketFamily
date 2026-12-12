namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>A selected native variant attribute and value.</summary>
public readonly record struct ShoppingListVariant(int VariantAttributeId, int ValueId);
