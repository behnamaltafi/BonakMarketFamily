using NUnit.Framework;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Messaging;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class StockNotificationPolicyTests
{
    [Test]
    public void Legacy_subscription_defaults_to_email_and_new_channels_are_disabled()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new BackInStockSubscription().Channel, Is.EqualTo(StockNotificationChannel.Email));
            Assert.That(new BackInStockSubscription().QueuedOnUtc, Is.Null);
            Assert.That(StockNotificationPolicy.Allows(new(), new(), StockNotificationChannel.InApp), Is.False);
            Assert.That(StockNotificationPolicy.Allows(new(), new(), StockNotificationChannel.Sms), Is.False);
        });
    }

    [TestCase(StockNotificationChannel.InApp)]
    [TestCase(StockNotificationChannel.Sms)]
    public void Global_and_store_ceiling_are_required_independently_of_order_sms(StockNotificationChannel channel)
    {
        var enabled = new CustomerNotificationSettings { StockInApp = true, StockSms = true };
        Assert.Multiple(() =>
        {
            Assert.That(StockNotificationPolicy.Allows(enabled, enabled, channel), Is.True);
            Assert.That(StockNotificationPolicy.Allows(enabled, new(), channel), Is.False);
            Assert.That(StockNotificationPolicy.Allows(new(), enabled, channel), Is.False);
            Assert.That(StockNotificationPolicy.Allows(enabled,
                new CustomerNotificationSettings { Enabled = false, StockInApp = true, StockSms = true }, channel), Is.False);
            Assert.That(StockNotificationPolicy.Allows(new() { SmsEnabled = true },
                new() { SmsEnabled = true }, channel), Is.False);
        });
    }
}
