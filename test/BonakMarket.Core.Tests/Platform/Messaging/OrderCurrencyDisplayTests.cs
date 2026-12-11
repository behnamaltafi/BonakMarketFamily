using NUnit.Framework;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class OrderCurrencyDisplayTests
{
    [Test]
    public void Uses_historical_rate_without_current_currency()
    {
        Assert.That(OrderCurrencyDisplay.Create("IRT", 0.1m).Amount(1500001m), Is.EqualTo(150000.1m));
        Assert.That(OrderCurrencyDisplay.Create("USD", 1m).Amount(120m), Is.EqualTo(120m));
        Assert.That(OrderCurrencyDisplay.Create("EUR", 0.92m).Amount(100m), Is.EqualTo(92m));
    }

    [TestCase(null, 1)]
    [TestCase("", 1)]
    [TestCase(" ", 1)]
    [TestCase("IRT", 0)]
    [TestCase("IRT", -1)]
    public void Invalid_historical_metadata_does_not_guess_currency(string code, int rate)
        => Assert.That(OrderCurrencyDisplay.Create(code, rate).Amount(100m), Is.Null);

    [Test]
    public void Line_amounts_convert_without_changing_quantity_or_tax_rate()
    {
        var line = new OrderLineDto(1, 2, 3, 11001m, 33003m)
        {
            UnitPriceExclTax = 10000m, PriceExclTax = 30000m,
            DiscountAmountInclTax = 1100m, DiscountAmountExclTax = 1000m, TaxRate = 10m
        };
        var result = OrderCurrencyDisplay.Create("IRT", 0.1m).Line(line);
        Assert.That(result, Is.EqualTo(line with { CurrencyCode = "IRT", UnitPriceInclTax = 1100.1m,
            PriceInclTax = 3300.3m, UnitPriceExclTax = 1000m, PriceExclTax = 3000m,
            DiscountAmountInclTax = 110m, DiscountAmountExclTax = 100m }));
        Assert.That(line.UnitPriceInclTax, Is.EqualTo(11001m));
    }

    [Test]
    public void Historical_currency_alias_does_not_relabel_unknown_totals()
    {
        var order = new OrderDto { CustomerCurrencyCode = "IRT", CurrencyRate = 0.1m,
            OrderTotal = OrderCurrencyDisplay.Create("IRT", 0.1m).Amount(125m) };
        Assert.That(order.CurrencyCode, Is.EqualTo("IRT"));
        order.OrderTotal = OrderCurrencyDisplay.Create("IRT", 0m).Amount(125m);
        Assert.That(order.CurrencyCode, Is.Null);
    }

    [Test]
    public void Financials_and_refunds_use_one_historical_rate()
    {
        var raw = new OrderFinancialsDto(1100m, 1000m, 110m, 100m, 55m, 50m, 22m, 20m,
            100m, 20m, 30m, 40m, -1m, 976m, 125m, "IRT", 0.1m);
        var conversion = OrderCurrencyDisplay.Create(raw.CustomerCurrencyCode, raw.CurrencyRate);
        Assert.That(conversion.Financials(raw), Is.EqualTo(new OrderFinancialsDto(
            110m, 100m, 11m, 10m, 5.5m, 5m, 2.2m, 2m, 10m, 2m, 3m, 4m, -0.1m, 97.6m, 12.5m, "IRT", 0.1m)));
        Assert.That(conversion.Financials(raw).CurrencyCode, Is.EqualTo("IRT"));
        Assert.That(OrderCurrencyDisplay.Create("IRT", 0m).Financials(raw).CurrencyCode, Is.Null);
        Assert.That(raw.Total, Is.EqualTo(976m));
        Assert.That(raw.RefundedAmount, Is.EqualTo(125m));
    }
}
