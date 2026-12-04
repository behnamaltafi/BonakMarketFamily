using System;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public class PardakhtNovinAttemptPolicyTests
{
    private static PardakhtNovinOrderSnapshot Snapshot()
        => new(42, Guid.NewGuid(), 7, 1, 1000m, "IRR", Guid.NewGuid());

    private static Order NativeOrder(PardakhtNovinOrderSnapshot snapshot)
        => new()
        {
            Id = snapshot.OrderId, OrderGuid = snapshot.OrderGuid, CustomerId = snapshot.CustomerId,
            StoreId = snapshot.StoreId, OrderTotal = snapshot.Amount, OrderStatus = OrderStatus.Pending,
            PaymentStatus = PaymentStatus.Pending, PaymentMethodSystemName = "Payments.PardakhtNovin",
            CustomerCurrencyCode = "IRT", CurrencyRate = 0.1m
        };

    [Test]
    public void Uses_trusted_base_currency_not_native_display_currency()
    {
        var snapshot = Snapshot();
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(NativeOrder(snapshot), snapshot), Is.True);
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(NativeOrder(snapshot), snapshot with { BaseCurrencyCode = "IRT" }), Is.False);
    }

    [Test]
    public void Rejects_wrong_order_customer_store_amount_and_provider()
    {
        var snapshot = Snapshot();
        var order = NativeOrder(snapshot);
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(order, snapshot with { OrderId = 43 }), Is.False);
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(order, snapshot with { OrderGuid = Guid.NewGuid() }), Is.False);
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(order, snapshot with { CustomerId = 8 }), Is.False);
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(order, snapshot with { StoreId = 2 }), Is.False);
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(order, snapshot with { Amount = 999m }), Is.False);
        order.PaymentMethodSystemName = "Payments.Prepayment";
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(order, snapshot), Is.False);
    }

    [Test]
    public void Rejects_cancelled_paid_and_existing_native_transaction()
    {
        var snapshot = Snapshot();
        var order = NativeOrder(snapshot);
        order.OrderStatus = OrderStatus.Cancelled;
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(order, snapshot), Is.False);
        order.OrderStatus = OrderStatus.Pending;
        order.PaymentStatus = PaymentStatus.Paid;
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(order, snapshot), Is.False);
        order.PaymentStatus = PaymentStatus.Pending;
        order.AuthorizationTransactionId = "existing";
        Assert.That(PardakhtNovinAttemptPolicy.IsPayable(order, snapshot), Is.False);
    }

    [Test]
    public void Callback_uses_native_store_path_and_public_id()
    {
        var id = Guid.NewGuid();
        var result = PardakhtNovinAttemptPolicy.BuildCallbackUrl(new Uri("https://store.example.test/shop/"), id);
        Assert.That(result.AbsoluteUri, Is.EqualTo("https://store.example.test/shop/payments/callback/pardakhtnovin/" + id.ToString("D")));
    }

    [TestCase("http://store.example.test/")]
    [TestCase("https://localhost/")]
    [TestCase("https://127.0.0.1/")]
    [TestCase("https://user@store.example.test/")]
    [TestCase("https://store.example.test/?a=b")]
    [TestCase("https://store.example.test/#fragment")]
    public void Callback_rejects_invalid_store_origin(string url)
        => Assert.Throws<InvalidOperationException>(() =>
            PardakhtNovinAttemptPolicy.BuildCallbackUrl(new Uri(url), Guid.NewGuid()));
}
