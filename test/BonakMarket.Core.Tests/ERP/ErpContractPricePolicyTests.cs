using System;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpContractPricePolicyTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static ErpContractRate Rate(string customer, decimal amount) => new(Guid.NewGuid().ToString(), customer, false,
        Today.AddDays(-1), Today.AddDays(1), amount);

    [Test]
    public void Same_product_has_different_verified_rates_for_different_customers()
    {
        ErpContractRate[] rates = [Rate("12", 100), Rate("13", 90), Rate(null, 120)];
        Assert.That(ErpContractPricePolicy.Resolve(rates, "12", Today, 12), Is.EqualTo(1200m));
        Assert.That(ErpContractPricePolicy.Resolve(rates, "13", Today, 12), Is.EqualTo(1080m));
        Assert.That(ErpContractPricePolicy.Resolve(rates, "14", Today, 12), Is.Null);
        Assert.That(ErpContractPricePolicy.Resolve(rates, null, Today, 12), Is.Null);
    }

    [Test]
    public void Ambiguous_or_contextual_rates_never_guess_a_price()
    {
        var direct = Rate("12", 100);
        Assert.That(ErpContractPricePolicy.Resolve([direct, Rate("12", 80)], "12", Today, 1), Is.Null);
        Assert.That(ErpContractPricePolicy.Resolve([direct, Rate(null, 80) with { OtherScopes = true }], "12", Today, 1), Is.Null);
        Assert.That(ErpContractPricePolicy.Resolve([direct, Rate("13", 80) with { OtherScopes = true }], "12", Today, 1), Is.EqualTo(100m));
        Assert.That(ErpContractPricePolicy.Resolve([direct with { Through = Today.AddDays(-1) }], "12", Today, 1), Is.Null);
        Assert.That(ErpContractPricePolicy.Resolve([direct with { From = null }], "12", Today, 1), Is.Null);
    }

    [Test]
    public void Calendar_and_inclusive_dates_are_explicit()
    {
        Assert.That(ErpContractPricePolicy.ParseDate("1403/01/01", "Persian"), Is.EqualTo(new DateOnly(2024, 3, 20)));
        Assert.That(ErpContractPricePolicy.ParseDate("2024-03-20", "Gregorian"), Is.EqualTo(new DateOnly(2024, 3, 20)));
        Assert.That(ErpContractPricePolicy.ParseDate("1403/13/01", "Persian"), Is.Null);
        Assert.That(ErpContractPricePolicy.Resolve([Rate("12", 100) with { From = Today, Through = Today }], "12", Today, 1), Is.EqualTo(100m));
    }

    [Test]
    public void Activation_is_disabled_by_default_and_requires_fallback_and_basis_approval()
    {
        var policy = new ErpContractPricingSettings();
        var units = new ErpCatalogApplicationSettings { NativeSmallestUnitId = 1, ErpSmallestUnitName = "unit" };
        Assert.DoesNotThrow(() => ErpContractPricePolicy.Validate(policy, units, null));
        policy.Enabled = true;
        Assert.Throws<ErpIntegrationException>(() => ErpContractPricePolicy.Validate(policy, units, "IRR"));
        policy.StoreId = 1;
        policy.SemanticsVerified = true;
        policy.NativeFallbackApproved = true;
        policy.IncludesTax = false;
        policy.DateCalendar = "Persian";
        policy.BusinessTimeZone = "Asia/Tehran";
        Assert.DoesNotThrow(() => ErpContractPricePolicy.Validate(policy, units, "IRR"));
    }
}
