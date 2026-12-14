using System;
using System.Text.Json;
using NUnit.Framework;
using BonakMarket.Core.Messaging;
using BonakMarket.Messaging.Services;

namespace BonakMarket.Core.Tests.Messaging;

[TestFixture]
public sealed class OrderSmsIntentTests
{
    [Test]
    public void Logical_identity_is_stable_and_scoped()
    {
        var intent = new OrderSmsIntent(Guid.NewGuid(), 42, 1, CustomerNotificationKind.OrderPlaced, true, DateTime.UtcNow);
        var id = intent.DeliveryId();
        Assert.Multiple(() =>
        {
            Assert.That(intent.IsValid, Is.True);
            Assert.That((intent with { OccurredOnUtc = DateTime.UtcNow.AddSeconds(1), PaidAtPlacement = false }).DeliveryId(), Is.EqualTo(id));
            Assert.That((intent with { CustomerId = 43 }).DeliveryId(), Is.Not.EqualTo(id));
            Assert.That((intent with { StoreId = 2 }).DeliveryId(), Is.Not.EqualTo(id));
            Assert.That((intent with { OrderGuid = Guid.NewGuid() }).DeliveryId(), Is.Not.EqualTo(id));
            Assert.That((intent with { Kind = CustomerNotificationKind.OrderCancelled }).DeliveryId(), Is.Not.EqualTo(id));
            Assert.That(intent.Envelope(false, Guid.NewGuid()).MessageId, Is.Not.EqualTo(id));
            Assert.That(intent.TemplateKey(true), Is.EqualTo("ORDERPLACEDPAID"));
            Assert.That(intent.TemplateKey(false), Is.EqualTo("ORDERPLACED"));
        });
        var roundtrip = JsonSerializer.Deserialize<OrderSmsIntent>(
            intent.Envelope(true, id).Payload, OrderSmsIntent.JsonOptions);
        Assert.That(roundtrip, Is.EqualTo(intent));
    }
}
