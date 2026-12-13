using System;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Messaging;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class OrderNotificationMilestonesTests
{
    [Test]
    public void New_pending_order_has_placement_milestone_only()
    {
        Assert.That(OrderNotificationMilestones.Detect(Pending(), null),
            Is.EqualTo(new[] { CustomerNotificationKind.OrderPlaced }));
    }

    [Test]
    public void Immediately_paid_placement_records_both_facts_but_free_order_does_not_report_payment()
    {
        var paid = Pending() with { PaymentStatusId = (int)PaymentStatus.Paid, PaidDateUtc = DateTime.UtcNow };
        Assert.That(OrderNotificationMilestones.Detect(paid, null), Is.EqualTo(new[]
        {
            CustomerNotificationKind.OrderPlaced, CustomerNotificationKind.PaymentConfirmed
        }));
        Assert.That(OrderNotificationMilestones.Detect(paid with { OrderTotal = 0m }, null),
            Is.EqualTo(new[] { CustomerNotificationKind.OrderPlaced }));
    }

    [Test]
    public void Paid_requires_native_paid_state_and_date()
    {
        var before = Pending();
        var authorized = before with { PaymentStatusId = (int)PaymentStatus.Authorized };
        var withoutDate = before with { PaymentStatusId = (int)PaymentStatus.Paid };
        var paid = withoutDate with { PaidDateUtc = DateTime.UtcNow };
        Assert.That(OrderNotificationMilestones.Detect(authorized, before), Is.Empty);
        Assert.That(OrderNotificationMilestones.Detect(withoutDate, before), Is.Empty);
        Assert.That(OrderNotificationMilestones.Detect(paid, withoutDate),
            Is.EqualTo(new[] { CustomerNotificationKind.PaymentConfirmed }));
        Assert.That(OrderNotificationMilestones.Detect(paid, paid), Is.Empty);
    }

    [Test]
    public void Partial_shipping_does_not_claim_full_shipping_or_delivery()
    {
        var before = Pending();
        var partial = before with { ShippingStatusId = (int)ShippingStatus.PartiallyShipped };
        var shipped = partial with { ShippingStatusId = (int)ShippingStatus.Shipped };
        var delivered = shipped with { ShippingStatusId = (int)ShippingStatus.Delivered };
        Assert.That(OrderNotificationMilestones.Detect(partial, before), Is.Empty);
        Assert.That(OrderNotificationMilestones.Detect(shipped, partial),
            Is.EqualTo(new[] { CustomerNotificationKind.OrderShipped }));
        Assert.That(OrderNotificationMilestones.Detect(delivered, shipped),
            Is.EqualTo(new[] { CustomerNotificationKind.OrderDelivered }));
        Assert.That(OrderNotificationMilestones.Detect(shipped, delivered), Is.Empty);
    }

    [Test]
    public void Cancellation_is_a_status_fact_not_a_refund_and_imported_terminal_orders_are_not_backfilled()
    {
        var before = Pending();
        var cancelled = before with { OrderStatusId = (int)OrderStatus.Cancelled };
        Assert.That(OrderNotificationMilestones.Detect(cancelled, before),
            Is.EqualTo(new[] { CustomerNotificationKind.OrderCancelled }));
        Assert.That(OrderNotificationMilestones.Detect(cancelled, cancelled), Is.Empty);
        Assert.That(OrderNotificationMilestones.Detect(cancelled, null), Is.Empty);
    }

    private static OrderNotificationState Pending() => new((int)OrderStatus.Pending,
        (int)PaymentStatus.Pending, (int)ShippingStatus.NotYetShipped, null, 1000m);
}
