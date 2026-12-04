using NUnit.Framework;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class OrderCurrencyDisplayTests
{
    [Test]
    public void Uses_historical_code_and_rate_without_current_currency()
    {
        var toman = OrderCurrencyDisplay.Create("IRT", 0.1m);
        Assert.That(toman.Total(1500001m), Is.EqualTo(new CurrencyAmountDto("IRT", 150000.1m)));
        Assert.That(OrderCurrencyDisplay.Create("USD", 1m).Total(120m),
            Is.EqualTo(new CurrencyAmountDto("USD", 120m)));
        Assert.That(OrderCurrencyDisplay.Create("EUR", 0.92m).Total(100m),
            Is.EqualTo(new CurrencyAmountDto("EUR", 92m)));
    }

    [TestCase(null, 1)]
    [TestCase("", 1)]
    [TestCase(" ", 1)]
    [TestCase("IRT", 0)]
    [TestCase("IRT", -1)]
    public void Invalid_historical_metadata_does_not_guess_currency(string code, int rate)
        => Assert.That(OrderCurrencyDisplay.Create(code, rate), Is.Null);

    [Test]
    public void Line_amounts_convert_without_changing_quantity_or_tax_rate()
    {
        var line = new OrderLineDto(1, 2, 3, 11001m, 33003m)
        {
            UnitPriceExclTax = 10000m, PriceExclTax = 30000m,
            DiscountAmountInclTax = 1100m, DiscountAmountExclTax = 1000m, TaxRate = 10m
        };
        var result = OrderCurrencyDisplay.Create("IRT", 0.1m).Line(line);
        Assert.That(result, Is.EqualTo(new OrderLineDisplayDto("IRT", 1100.1m, 3300.3m,
            1000m, 3000m, 110m, 100m)));
        Assert.That(line.Quantity, Is.EqualTo(3));
        Assert.That(line.TaxRate, Is.EqualTo(10m));
    }

    [Test]
    public void Financials_and_refunds_use_one_historical_rate()
    {
        var raw = new OrderFinancialsDto(1100m, 1000m, 110m, 100m, 55m, 50m, 22m, 20m,
            100m, 20m, 30m, 40m, -1m, 976m, 125m, "IRT", 0.1m);
        var display = OrderCurrencyDisplay.Create(raw.CustomerCurrencyCode, raw.CurrencyRate);
        Assert.That(display.Financials(raw), Is.EqualTo(new OrderFinancialsDisplayDto("IRT",
            110m, 100m, 11m, 10m, 5.5m, 5m, 2.2m, 2m, 10m, 2m, 3m, 4m, -0.1m, 97.6m, 12.5m)));
        Assert.That(display.Payment(raw.Total, raw.RefundedAmount),
            Is.EqualTo(new OrderPaymentDisplayDto("IRT", 97.6m, 12.5m)));
        Assert.That(raw.Total, Is.EqualTo(976m));
        Assert.That(raw.RefundedAmount, Is.EqualTo(125m));
    }
}
