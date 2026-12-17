using NUnit.Framework;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Messaging;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class ShoppingListNotificationThrottleTests
{
    [Test]
    public void Stock_and_promotion_have_independent_cooldowns_and_share_daily_limit()
    {
        ShoppingListAlertKind[] proposed = [ShoppingListAlertKind.BackInStock, ShoppingListAlertKind.Discount];
        Assert.That(ShoppingListNotificationThrottle.Select(proposed, [], 1),
            Is.EqualTo(new[] { ShoppingListAlertKind.BackInStock }));
        Assert.That(ShoppingListNotificationThrottle.Select(proposed, [CustomerNotificationKind.ShoppingListPriceDrop], 10),
            Is.EqualTo(new[] { ShoppingListAlertKind.BackInStock }));
        Assert.That(ShoppingListNotificationThrottle.Select(proposed, [CustomerNotificationKind.ShoppingListBackInStock], 10),
            Is.EqualTo(new[] { ShoppingListAlertKind.Discount }));
        Assert.That(ShoppingListNotificationThrottle.Select(proposed, [], 0), Is.Empty);
        Assert.That(ShoppingListNotificationThrottle.Select(proposed, [CustomerNotificationKind.BackInStock,
            CustomerNotificationKind.OrderPlaced], 2), Is.EqualTo(proposed));
    }

    [Test]
    public void Operational_limits_are_clamped_even_for_invalid_advanced_settings()
    {
        var options = NotificationProcessingOptions.From(new MessagingSettings
        {
            StockNotificationBatchSize = int.MaxValue, ListNotificationBatchSize = 0,
            NotificationPassSeconds = -1, ListNotificationDailyLimit = 200, ListNotificationCooldownHours = 0
        });
        Assert.That(options, Is.EqualTo(new NotificationProcessingOptions(500, 1, 5, 100, 1)));
    }
}
