using System;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.Behpardakht;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class OnlinePaymentPolicyTests
{
    [TestCase(PardakhtNovinProvider.SystemName, "pardakhtnovin")]
    [TestCase(ZarinpalProvider.SystemName, "zarinpal")]
    [TestCase(BehpardakhtProvider.SystemName, "behpardakht")]
    public void Trusted_snapshot_and_callback_are_provider_bound(string provider, string segment)
    {
        var snapshot = new OnlinePaymentSnapshot(42, Guid.NewGuid(), 7, 1, 1000m, "IRR", Guid.NewGuid(), provider);
        var order = new Order
        {
            Id = snapshot.OrderId, OrderGuid = snapshot.OrderGuid, CustomerId = snapshot.CustomerId,
            StoreId = snapshot.StoreId, OrderTotal = snapshot.Amount,
            OrderStatus = OrderStatus.Pending, PaymentStatus = PaymentStatus.Pending,
            PaymentMethodSystemName = provider
        };
        Assert.That(OnlinePaymentPolicy.IsPayable(order, snapshot), Is.True);
        Assert.That(OnlinePaymentPolicy.IsPayable(order, snapshot with { ProviderSystemName = "Payments.Prepayment" }), Is.False);
        Assert.That(OnlinePaymentPolicy.IsPayable(order, snapshot with { BaseCurrencyCode = "IRT" }), Is.False);
        order.PaymentMethodSystemName = provider == PardakhtNovinProvider.SystemName
            ? ZarinpalProvider.SystemName : PardakhtNovinProvider.SystemName;
        Assert.That(OnlinePaymentPolicy.IsPayable(order, snapshot), Is.False);
        var id = Guid.NewGuid();
        var url = OnlinePaymentPolicy.BuildCallbackUrl(new Uri("https://store.example.test/shop/"), id, provider);
        Assert.That(url.AbsoluteUri, Is.EqualTo("https://store.example.test/shop/payments/callback/" + segment + "/" + id.ToString("D")));
    }

    [Test]
    public void Behpardakht_candidate_must_match_independent_verified_reference()
    {
        var now = DateTime.UtcNow;
        var attempt = new PaymentAttempt(42, 1, BehpardakhtProvider.SystemName, Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 1000m, "IRR", PaymentAmountUnit.Rial, now);
        attempt.BindOrderIdentity(Guid.NewGuid(), 7, now);
        attempt.BeginInitiation(now);
        attempt.RecordAuthority("AbC123", null, now);
        attempt.BeginVerification(now, "456");
        Assert.That(OnlinePaymentSettlementPolicy.HasVerifiedEvidence(attempt), Is.False);
        attempt.RecordVerifiedPayment("AbC123", "457", 1000, PaymentAmountUnit.Rial, now);
        Assert.That(OnlinePaymentSettlementPolicy.HasVerifiedEvidence(attempt), Is.False);
    }
}
