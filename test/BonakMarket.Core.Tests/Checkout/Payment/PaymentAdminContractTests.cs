using System;
using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Controllers;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class PaymentAdminContractTests
{
    [TestCase(PaymentGatewayCatalog.PardakhtNovin, OnlineCheckoutPolicy.PardakhtNovin)]
    [TestCase(PaymentGatewayCatalog.Zarinpal, OnlineCheckoutPolicy.Zarinpal)]
    [TestCase(PaymentGatewayCatalog.Behpardakht, OnlineCheckoutPolicy.Behpardakht)]
    public void Provider_keys_map_to_native_system_names(string key, string systemName)
    {
        Assert.That(PaymentGatewayCatalog.IsProvider(key), Is.True);
        Assert.That(PaymentGatewayCatalog.SystemName(key), Is.EqualTo(systemName));
        Assert.That(PaymentGatewayCatalog.IsFilter(key), Is.True);
    }

    [Test]
    public void All_is_only_a_filter_and_unknown_keys_are_rejected()
    {
        Assert.That(PaymentGatewayCatalog.IsFilter("all"), Is.True);
        Assert.That(PaymentGatewayCatalog.IsProvider("all"), Is.False);
        Assert.That(PaymentGatewayCatalog.IsProvider("PayPal"), Is.False);
        Assert.Throws<ArgumentException>(() => PaymentGatewayCatalog.SystemName("all"));
    }

    [TestCase(PaymentGatewayCatalog.All, 3)]
    [TestCase(PaymentGatewayCatalog.PardakhtNovin, 1)]
    [TestCase(PaymentGatewayCatalog.Zarinpal, 1)]
    [TestCase(PaymentGatewayCatalog.Behpardakht, 1)]
    public void Operational_provider_filter_excludes_unknown_attempts(string provider, int expectedCount)
    {
        var attempts = new[] { OnlineCheckoutPolicy.PardakhtNovin, OnlineCheckoutPolicy.Zarinpal,
            OnlineCheckoutPolicy.Behpardakht, "Payments.Unknown" }
            .Select(name => new PaymentAttempt(1, 1, name, Guid.NewGuid(), Guid.NewGuid(),
                Guid.NewGuid(), 1000m, "IRR", PaymentAmountUnit.Rial, DateTime.UtcNow))
            .AsQueryable();

        var result = PaymentGatewayCatalog.FilterAttempts(attempts, provider).ToList();
        Assert.That(result, Has.Count.EqualTo(expectedCount));
        Assert.That(result.Any(x => x.ProviderSystemName == "Payments.Unknown"), Is.False);
        if (provider != PaymentGatewayCatalog.All)
        {
            Assert.That(result.Single().ProviderSystemName, Is.EqualTo(PaymentGatewayCatalog.SystemName(provider)));
        }
        Assert.Throws<ArgumentException>(() => PaymentGatewayCatalog.FilterAttempts(attempts, "unknown"));
    }

    [Test]
    public void Search_rejects_invalid_order_status_id_or_date_range()
    {
        Assert.That(new PaymentHistoryFilterModel().IsValid(), Is.True);
        Assert.That(new PaymentHistoryFilterModel { OrderId = 0 }.IsValid(), Is.False);
        Assert.That(new PaymentHistoryFilterModel { PaymentId = Guid.Empty }.IsValid(), Is.False);
        Assert.That(new PaymentHistoryFilterModel { Status = -1 }.IsValid(), Is.False);
        Assert.That(new PaymentHistoryFilterModel { Status = (int)PaymentAttemptStatus.Unknown }.IsValid(), Is.True);
        Assert.That(new PaymentHistoryFilterModel
        {
            FromUtc = DateTime.UtcNow, ToUtc = DateTime.UtcNow.AddDays(-1)
        }.IsValid(), Is.False);
    }

    [Test]
    public void Legacy_admin_controller_cannot_write_and_all_grid_posts_use_antiforgery()
    {
        var legacy = typeof(PardakhtNovinController);
        Assert.That(legacy.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Any(x => x.IsDefined(typeof(HttpPostAttribute), true)), Is.False);
        var admin = typeof(PaymentGatewayAdminController);
        foreach (var action in new[] { "Save", "HistoryData", "ReconciliationData", "Inquiry", "CreateRefund", "CancelRefund", "SubmitRefund", "ReviewRefund" })
        {
            var method = admin.GetMethod(action);
            Assert.That(method.IsDefined(typeof(HttpPostAttribute), true), Is.True);
            Assert.That(method.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), true), Is.True);
        }
    }

    [Test]
    public void Operational_detail_contract_excludes_secrets_and_callback_payload()
    {
        var props = typeof(PaymentDetailsModel).GetProperties().Select(x => x.Name).ToArray();
        foreach (var name in new[] { "Authority", "IdempotencyKey", "MerchantAccountId", "MerchantConfigurationId",
            "ConfirmationCandidateReferenceId", "Credential", "Password", "ConfirmationReferenceId" })
        {
            Assert.That(props, Does.Not.Contain(name));
        }
    }
}
