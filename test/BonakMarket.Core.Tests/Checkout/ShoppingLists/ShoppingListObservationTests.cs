using System;
using NUnit.Framework;
using BonakMarket.Core.Checkout.ShoppingLists;

namespace BonakMarket.Core.Tests.Checkout.ShoppingLists;

[TestFixture]
public sealed class ShoppingListObservationTests
{
    private static readonly ShoppingListNotificationPreferences All = new(true, true, true);
    private static readonly DateTime Due = new(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);

    [Test]
    public void First_observation_is_silent_and_real_transitions_advance_once()
    {
        var state = new ShoppingListObservation();
        var revision = state.Revision;
        Assert.That(Advance(state, new(false, 100m, false, "basis")), Is.Empty);
        Assert.That(state.Revision, Is.Not.EqualTo(revision));
        Assert.That(Advance(state, new(true, 90m, true, "basis")),
            Is.EqualTo(new[] { ShoppingListAlertKind.BackInStock, ShoppingListAlertKind.Discount }));
        Assert.That(Advance(state, new(true, 90m, true, "basis")), Is.Empty);
        Assert.That(Advance(state, new(true, 85m, true, "basis")),
            Is.EqualTo(new[] { ShoppingListAlertKind.PriceDrop }));
        Assert.That(state.NextCheckUtc, Is.EqualTo(Due));
    }

    [Test]
    public void Unknown_or_changed_basis_does_not_create_false_price_alerts()
    {
        var state = new ShoppingListObservation();
        Advance(state, new(false, 100m, false, "first"));
        Assert.That(Advance(state, new(false, 10m, true, "second")), Is.Empty);
        Assert.That(Advance(state, new(null, null, null, null)), Is.Empty);
        Assert.That(Advance(state, new(true, 1m, true, "second")), Is.Empty);
    }

    [Test]
    public void Disabled_preferences_clear_only_their_own_baselines()
    {
        var state = new ShoppingListObservation();
        Advance(state, new(false, 100m, false, "basis"));
        Assert.That(ShoppingListObservationTransitions.Advance(state,
            new(false, 90m, false, "basis"), new(true, false, true), Due), Is.Empty);
        Assert.That(state.UnitPrice, Is.Null);
        Assert.That(state.Available, Is.False);
        Assert.That(state.Discounted, Is.False);
        Assert.That(Advance(state, new(true, 80m, false, "basis")),
            Is.EqualTo(new[] { ShoppingListAlertKind.BackInStock }));
    }

    [Test]
    public void Discount_opt_out_does_not_suppress_a_comparable_price_drop()
    {
        var state = new ShoppingListObservation();
        var preferences = new ShoppingListNotificationPreferences(false, true, false);
        ShoppingListObservationTransitions.Advance(state, new(true, 100m, false, "basis"), preferences, Due);
        Assert.That(ShoppingListObservationTransitions.Advance(state,
            new(true, 90m, true, "basis"), preferences, Due),
            Is.EqualTo(new[] { ShoppingListAlertKind.PriceDrop }));
    }

    [Test]
    public void Admin_policy_change_creates_silent_baseline_even_if_both_policies_are_enabled()
    {
        var state = new ShoppingListObservation();
        ShoppingListObservationTransitions.Advance(state, new(false, 100m, false, "basis"), All, Due, "first");
        Assert.That(ShoppingListObservationTransitions.Advance(state, new(true, 50m, true, "basis"),
            All, Due, "second"), Is.Empty);
        Assert.That(state.PolicyRevision, Is.EqualTo("second"));
        Assert.That(ShoppingListObservationTransitions.Advance(state, new(true, 40m, true, "basis"),
            All, Due, "second"), Is.EqualTo(new[] { ShoppingListAlertKind.PriceDrop }));
    }

    private static System.Collections.Generic.IReadOnlyList<ShoppingListAlertKind> Advance(
        ShoppingListObservation state, ShoppingListObservationSample sample) =>
        ShoppingListObservationTransitions.Advance(state, sample, All, Due);
}
