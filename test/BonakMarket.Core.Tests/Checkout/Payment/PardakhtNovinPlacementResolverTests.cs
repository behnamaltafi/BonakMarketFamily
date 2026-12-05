using System;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class PardakhtNovinPlacementResolverTests
{
    private static Order NativeOrder() => new()
    {
        Id = 42, OrderGuid = Guid.NewGuid(), CustomerId = 7, StoreId = 1,
        OrderTotal = 1000m, PaymentMethodSystemName = "Payments.PardakhtNovin",
        OrderStatus = OrderStatus.Pending, PaymentStatus = PaymentStatus.Pending,
        CustomerCurrencyCode = "IRT", CurrencyRate = 0.1m
    };

    private static CheckoutPlacementEvidence Evidence(Order order)
        => new(order.OrderGuid, order.CustomerId, order.StoreId, order.PaymentMethodSystemName,
            order.OrderTotal, "IRR", DateTime.UtcNow);

    [Test]
    public void Original_base_currency_and_amount_are_used_instead_of_display_currency()
    {
        var order = NativeOrder();
        var key = Guid.NewGuid();
        var result = OnlinePaymentPlacementResolver.CreateSnapshot(order, Evidence(order), key);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.BaseCurrencyCode, Is.EqualTo("IRR"));
        Assert.That(result.Amount, Is.EqualTo(1000m));
        Assert.That(result.IdempotencyKey, Is.EqualTo(key));
    }

    [Test]
    public void Missing_or_mismatched_evidence_never_allows_initiation()
    {
        var order = NativeOrder();
        var receipt = Evidence(order);
        var key = Guid.NewGuid();
        foreach (var invalid in new[] { null, receipt with { OrderGuid = Guid.NewGuid() },
            receipt with { CustomerId = 8 }, receipt with { StoreId = 2 },
            receipt with { AcceptedTotal = 999m }, receipt with { BaseCurrencyCode = "IRT" },
            receipt with { PaymentMethodSystemName = "Payments.Prepayment" } })
        {
            Assert.That(OnlinePaymentPlacementResolver.CreateSnapshot(order, invalid, key), Is.Null);
        }

        order.PaymentStatus = PaymentStatus.Paid;
        Assert.That(OnlinePaymentPlacementResolver.CreateSnapshot(order, receipt, key), Is.Null);
    }
}
