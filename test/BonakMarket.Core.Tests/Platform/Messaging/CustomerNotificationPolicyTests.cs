using System;
using NUnit.Framework;
using BonakMarket.Core.Messaging;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class CustomerNotificationPolicyTests
{
    [Test]
    public void Defaults_preserve_existing_milestones()
    {
        foreach (var kind in Enum.GetValues<CustomerNotificationKind>())
        {
            Assert.That(CustomerNotificationPolicy.Allows(new(), new(), kind),
                Is.EqualTo((int)kind >= (int)CustomerNotificationKind.OrderPlaced && (int)kind <= (int)CustomerNotificationKind.OrderCancelled));
        }
    }

    [Test]
    public void Global_and_store_switches_are_both_required()
    {
        foreach (var kind in Enum.GetValues<CustomerNotificationKind>())
        {
            Assert.That(CustomerNotificationPolicy.Allows(new() { Enabled = false }, new(), kind), Is.False);
            Assert.That(CustomerNotificationPolicy.Allows(new(), new() { Enabled = false }, kind), Is.False);
        }
        Assert.That(CustomerNotificationPolicy.AllowsAny(new() { Enabled = false }, new()), Is.False);
    }

    [Test]
    public void Store_cannot_override_global_event_disable_and_other_events_are_unaffected()
    {
        var global = new CustomerNotificationSettings { OrderPlaced = false };
        var store = new CustomerNotificationSettings { PaymentConfirmed = false };
        Assert.That(CustomerNotificationPolicy.Allows(global, store, CustomerNotificationKind.OrderPlaced), Is.False);
        Assert.That(CustomerNotificationPolicy.Allows(global, store, CustomerNotificationKind.PaymentConfirmed), Is.False);
        Assert.That(CustomerNotificationPolicy.Allows(global, store, CustomerNotificationKind.OrderDelivered), Is.True);
    }

    [Test]
    public void All_disabled_and_unknown_event_are_rejected()
    {
        var disabled = new CustomerNotificationSettings
        {
            OrderPlaced = false, PaymentConfirmed = false, OrderShipped = false,
            OrderDelivered = false, OrderCancelled = false
        };
        Assert.That(CustomerNotificationPolicy.AllowsAny(new(), disabled), Is.False);
        Assert.That(CustomerNotificationPolicy.Allows(new(), new(), (CustomerNotificationKind)999), Is.False);
    }
    [Test]
    public void Sms_is_disabled_by_default_and_independent_of_in_app_events()
    {
        var global = new CustomerNotificationSettings { SmsEnabled = true, OrderPlacedSms = true, OrderPlaced = false };
        var store = new CustomerNotificationSettings { SmsEnabled = true, OrderPlacedSms = true, OrderPlaced = false };

        Assert.Multiple(() =>
        {
            Assert.That(OrderSmsNotificationPolicy.AllowsAny(new(), new()), Is.False);
            Assert.That(OrderSmsNotificationPolicy.Allows(global, store, CustomerNotificationKind.OrderPlaced), Is.True);
            Assert.That(CustomerNotificationPolicy.Allows(global, store, CustomerNotificationKind.OrderPlaced), Is.False);
            Assert.That(OrderSmsNotificationPolicy.Allows(global, store, CustomerNotificationKind.PaymentConfirmed), Is.False);
            store.SmsEnabled = false;
            Assert.That(OrderSmsNotificationPolicy.AllowsAny(global, store), Is.False);
            store.SmsEnabled = true;
            global.Enabled = false;
            Assert.That(OrderSmsNotificationPolicy.AllowsAny(global, store), Is.False);
        });
    }
}
