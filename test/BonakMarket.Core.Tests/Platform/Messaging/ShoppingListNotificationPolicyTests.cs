using NUnit.Framework;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Messaging;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class ShoppingListNotificationPolicyTests
{
    [Test]
    public void Defaults_are_off_and_global_ceiling_cannot_be_overridden()
    {
        var all = new ShoppingListNotificationPreferences(true, true, true);
        var enabled = new CustomerNotificationSettings
        {
            ListStockInApp = true, ListPriceDropInApp = true, ListDiscountInApp = true
        };
        Assert.That(ShoppingListNotificationPolicy.Any(ShoppingListNotificationPolicy.Effective(new(), enabled, all)), Is.False);
        Assert.That(ShoppingListNotificationPolicy.Effective(enabled, enabled, all), Is.EqualTo(all));
        Assert.That(ShoppingListNotificationPolicy.Effective(enabled, enabled, new(false, true, false)),
            Is.EqualTo(new ShoppingListNotificationPreferences(false, true, false)));
        enabled.Enabled = false;
        Assert.That(ShoppingListNotificationPolicy.Any(ShoppingListNotificationPolicy.Effective(enabled, enabled, all)), Is.False);
    }

    [Test]
    public void Store_can_disable_one_event_without_affecting_order_or_stock_policy()
    {
        var global = new CustomerNotificationSettings
        {
            ListStockInApp = true, ListPriceDropInApp = true, ListDiscountInApp = true
        };
        var store = new CustomerNotificationSettings { ListStockInApp = true, ListDiscountInApp = true };
        Assert.That(ShoppingListNotificationPolicy.Effective(global, store, new(true, true, true)),
            Is.EqualTo(new ShoppingListNotificationPreferences(true, false, true)));
        Assert.That(CustomerNotificationPolicy.Allows(global, store, CustomerNotificationKind.OrderPlaced), Is.True);
        Assert.That(store.StockInApp, Is.False);
    }
}
