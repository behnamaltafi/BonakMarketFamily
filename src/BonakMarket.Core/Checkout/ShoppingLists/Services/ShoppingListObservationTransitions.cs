namespace BonakMarket.Core.Checkout.ShoppingLists;

/// <summary>Detects transitions from comparable observations without performing any commerce calculation or delivery.</summary>
public static class ShoppingListObservationTransitions
{
    /// <summary>Applies an observation and returns eligible transitions. Persist the returned events and new revision atomically.</summary>
    public static IReadOnlyList<ShoppingListAlertKind> Advance(ShoppingListObservation state,
        ShoppingListObservationSample sample, ShoppingListNotificationPreferences enabled, DateTime nextCheckUtc,
        string policyRevision = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentNullException.ThrowIfNull(enabled);

        if (!string.Equals(state.PolicyRevision, policyRevision, StringComparison.Ordinal))
        {
            state.Available = null;
            state.UnitPrice = null;
            state.Discounted = null;
            state.PriceBasis = null;
        }
        state.PolicyRevision = policyRevision;

        bool? available = enabled.BackInStock ? sample.Available : null;
        bool hasPrice = sample.UnitPrice is >= 0 && !string.IsNullOrEmpty(sample.PriceBasis);
        decimal? price = enabled.PriceDrop && hasPrice ? sample.UnitPrice : null;
        bool? discounted = enabled.Discount && hasPrice ? sample.Discounted : null;
        string basis = price.HasValue || discounted.HasValue ? sample.PriceBasis : null;
        bool comparable = basis != null && string.Equals(basis, state.PriceBasis, StringComparison.Ordinal);

        var events = new List<ShoppingListAlertKind>(2);
        if (state.Available == false && available == true)
        {
            events.Add(ShoppingListAlertKind.BackInStock);
        }

        if (comparable && state.Discounted == false && discounted == true)
        {
            events.Add(ShoppingListAlertKind.Discount);
        }
        else if (comparable && state.UnitPrice.HasValue && price.HasValue && price.Value < state.UnitPrice.Value)
        {
            events.Add(ShoppingListAlertKind.PriceDrop);
        }

        state.Available = available;
        state.UnitPrice = price;
        state.Discounted = discounted;
        state.PriceBasis = basis;
        state.NextCheckUtc = nextCheckUtc;
        state.Revision = Guid.NewGuid();
        return events;
    }
}
