using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class OrderCancellationPolicyTests
{
    [Test]
    public void Eligible_pending_cash_on_delivery_order()
    {
        Assert.That(OrderCancellationPolicy.IsCandidate(Candidate()), Is.True);
    }

    [TestCase(OrderStatus.Processing)]
    [TestCase(OrderStatus.Complete)]
    [TestCase(OrderStatus.Cancelled)]
    public void Other_order_states_are_not_customer_cancellable(OrderStatus status)
    {
        var order = Candidate();
        order.OrderStatus = status;
        Assert.That(OrderCancellationPolicy.IsCandidate(order), Is.False);
    }

    [TestCase(PaymentStatus.Authorized)]
    [TestCase(PaymentStatus.Paid)]
    [TestCase(PaymentStatus.Refunded)]
    [TestCase(PaymentStatus.PartiallyRefunded)]
    [TestCase(PaymentStatus.Voided)]
    public void Other_payment_states_are_not_customer_cancellable(PaymentStatus status)
    {
        var order = Candidate();
        order.PaymentStatus = status;
        Assert.That(OrderCancellationPolicy.IsCandidate(order), Is.False);
    }

    [TestCase(ShippingStatus.PartiallyShipped)]
    [TestCase(ShippingStatus.Shipped)]
    [TestCase(ShippingStatus.Delivered)]
    [TestCase(ShippingStatus.ShippingNotRequired)]
    public void Other_shipping_states_are_not_customer_cancellable(ShippingStatus status)
    {
        var order = Candidate();
        order.ShippingStatus = status;
        Assert.That(OrderCancellationPolicy.IsCandidate(order), Is.False);
    }

    [TestCase("Payments.Prepayment")]
    [TestCase("Payments.PardakhtNovin")]
    [TestCase("")]
    public void Other_payment_methods_are_not_customer_cancellable(string method)
    {
        var order = Candidate();
        order.PaymentMethodSystemName = method;
        Assert.That(OrderCancellationPolicy.IsCandidate(order), Is.False);
    }

    [Test]
    public void Historical_money_or_payment_evidence_blocks_cancellation()
    {
        var cases = new Action<Order>[]
        {
            x => x.PaidDateUtc = DateTime.UtcNow,
            x => x.CompletedOn = DateTime.UtcNow,
            x => x.RefundedAmount = 1m,
            x => x.CreditBalance = 1m,
            x => x.RewardPointsWereAdded = true,
            x => x.HasNewPaymentNotification = true,
            x => x.PaymentReferenceHashCode = 1,
            x => x.AuthorizationTransactionId = "reference",
            x => x.AuthorizationTransactionCode = "reference",
            x => x.CaptureTransactionId = "reference",
            x => x.SubscriptionTransactionId = "reference",
            x => x.Deleted = true,
            x => x.OrderGuid = Guid.Empty,
            x => x.OrderTotal = 0m
        };

        foreach (var change in cases)
        {
            var order = Candidate();
            change(order);
            Assert.That(OrderCancellationPolicy.IsCandidate(order), Is.False);
        }
    }

    [Test]
    public void Placement_must_match_order_owner_store_method_and_amount()
    {
        var order = Candidate();
        var evidence = new CheckoutPlacementEvidence(order.OrderGuid, order.CustomerId,
            order.StoreId, order.PaymentMethodSystemName, order.OrderTotal, "IRR", DateTime.UtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(OrderCancellationPolicy.MatchesPlacement(order, evidence), Is.True);
            Assert.That(OrderCancellationPolicy.MatchesPlacement(order, null), Is.False);
            Assert.That(OrderCancellationPolicy.MatchesPlacement(order, evidence with { OrderGuid = Guid.NewGuid() }), Is.False);
            Assert.That(OrderCancellationPolicy.MatchesPlacement(order, evidence with { CustomerId = 99 }), Is.False);
            Assert.That(OrderCancellationPolicy.MatchesPlacement(order, evidence with { StoreId = 99 }), Is.False);
            Assert.That(OrderCancellationPolicy.MatchesPlacement(order, evidence with { PaymentMethodSystemName = "Payments.Prepayment" }), Is.False);
            Assert.That(OrderCancellationPolicy.MatchesPlacement(order, evidence with { AcceptedTotal = 1m }), Is.False);
        });
    }

    [Test]
    public void Release_gate_defaults_to_disabled()
    {
        var empty = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var enabled = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string> { [OrderCancellationPolicy.EnableKey] = "true" }).Build();

        Assert.That(OrderCancellationPolicy.IsEnabled(empty), Is.False);
        Assert.That(OrderCancellationPolicy.IsEnabled(enabled), Is.True);
    }

    private static Order Candidate() => new()
    {
        OrderGuid = Guid.NewGuid(),
        CustomerId = 7,
        StoreId = 1,
        OrderStatus = OrderStatus.Pending,
        PaymentStatus = PaymentStatus.Pending,
        ShippingStatus = ShippingStatus.NotYetShipped,
        PaymentMethodSystemName = OfflineCheckoutPolicy.CashOnDelivery,
        OrderTotal = 100000m
    };
}
