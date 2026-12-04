using System;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class StorefrontCurrencyDisplayTests
{
    private static ICurrencyService CreateService(bool sameCurrency = false)
    {
        var rial = new Currency { Id = 1, CurrencyCode = "IRR", Rate = 1m };
        var toman = new Currency { Id = 2, CurrencyCode = "IRT", Rate = 0.1m };
        var service = new Mock<ICurrencyService>();
        service.SetupGet(x => x.PrimaryCurrency).Returns(rial);
        service.Setup(x => x.ConvertToWorkingCurrency(It.IsAny<decimal>()))
            .Returns((decimal amount) => new Money(amount, rial).ExchangeTo(sameCurrency ? rial : toman, rial));
        return service.Object;
    }

    [Test]
    public void Cart_summary_converts_every_monetary_field_without_changing_primary_amounts()
    {
        var summary = new CartSummaryDto(1, 2, 2, "IRR", 1500001m, 100000m, 1400001m, 50000m,
            20000m, 10000m, true, 5000m, 1000m, 10, 2000m, 1362001m, null);
        var result = StorefrontCurrencyDisplay.Summary(CreateService(), summary);
        Assert.That(result with { Display = null }, Is.EqualTo(summary));
        Assert.That(result.Display, Is.EqualTo(new CartSummaryDisplayDto("IRT", 150000.1m, 10000m,
            140000.1m, 5000m, 2000m, 1000m, 500m, 100m, 200m, 136200.1m, null)));
    }

    [Test]
    public void Unknown_or_hidden_prices_stay_unknown()
    {
        var summary = new CartSummaryDto(1, 1, 1, null, null, null, null, null, null, null, null,
            null, null, null, null, null, null);
        var service = new Mock<ICurrencyService>(MockBehavior.Strict);
        Assert.That(StorefrontCurrencyDisplay.Summary(service.Object, summary).Display, Is.Null);
        Assert.That(StorefrontCurrencyDisplay.GiftCard(service.Object,
            new CartGiftCardDto(1, "****", null, null)).Display, Is.Null);
    }

    [Test]
    public void Lines_gift_cards_and_totals_preserve_primary_values()
    {
        var currencies = CreateService();
        var line = new CartLinePricingDto("IRR", 10001m, 12000m, 20002m, 3998m, true);
        var result = StorefrontCurrencyDisplay.Line(currencies, line);
        Assert.That(result with { Display = null }, Is.EqualTo(line));
        Assert.That(result.Display, Is.EqualTo(new CartLineDisplayDto("IRT", 1000.1m, 1200m, 2000.2m, 399.8m)));

        var gift = new CartGiftCardDto(1, "****1234", 125m, null);
        Assert.That(StorefrontCurrencyDisplay.GiftCard(currencies, gift).Display,
            Is.EqualTo(new CartGiftCardDisplayDto("IRT", 12.5m, null)));
        var total = new CartTotalDto(null, 0m, "IRR");
        Assert.That(StorefrontCurrencyDisplay.Total(currencies, total).Display,
            Is.EqualTo(new CartTotalDisplayDto("IRT", null, 0m)));
    }

    [Test]
    public void Shipping_and_review_keep_exact_base_preconditions()
    {
        var currencies = CreateService();
        var option = new CheckoutShippingOptionDto(1, "Provider", "Shipping", "", 10001m);
        var shipping = StorefrontCurrencyDisplay.Shipping(currencies, option);
        Assert.That(shipping.Rate, Is.EqualTo(option.Rate));
        Assert.That(shipping.CurrencyCode, Is.EqualTo("IRR"));
        Assert.That(shipping.Display, Is.EqualTo(new CurrencyAmountDto("IRT", 1000.1m)));

        var review = new CheckoutReviewDto(Guid.NewGuid(), 5, "IRR", 1500001m, "fingerprint", true);
        var result = StorefrontCurrencyDisplay.Review(currencies, review);
        Assert.That(result with { Display = null }, Is.EqualTo(review));
        Assert.That(result.Display, Is.EqualTo(new CurrencyAmountDto("IRT", 150000.1m)));
    }

    [Test]
    public void Same_working_and_primary_currency_does_not_change_amount()
    {
        Assert.That(StorefrontCurrencyDisplay.Money(CreateService(true), 125m),
            Is.EqualTo(new CurrencyAmountDto("IRR", 125m)));
    }
}
