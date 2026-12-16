namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Native observations supplied by the evaluator; null values mean unsupported or unknown, not false or zero.</summary>
public sealed record ShoppingListObservationSample(bool? Available, decimal? UnitPrice, bool? Discounted, string PriceBasis);
