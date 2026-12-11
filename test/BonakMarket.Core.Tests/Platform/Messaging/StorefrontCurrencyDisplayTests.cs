using System;
using System.Linq;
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
    public void Cart_summary_has_one_currency_and_preserves_native_input()
    {
        var summary = new CartSummaryDto(1, 2, 2, "IRR", 1500001m, 100000m, 1400001m, 50000m,
            20000m, 10000m, true, 5000m, 1000m, 10, 2000m, 1362001m, null);
        var result = StorefrontCurrencyDisplay.Summary(CreateService(), summary);
        Assert.That(result, Is.EqualTo(new CartSummaryDto(1, 2, 2, "IRT", 150000.1m, 10000m,
            140000.1m, 5000m, 2000m, 1000m, true, 500m, 100m, 10, 200m, 136200.1m, null)));
        Assert.That(summary.EstimatedTotal, Is.EqualTo(1362001m));
    }

    [Test]
    public void Unknown_or_hidden_prices_stay_unknown()
    {
        var summary = new CartSummaryDto(1, 1, 1, null, null, null, null, null, null, null,
            null, null, null, null, null, null, PayableTotal: null);
        var service = new Mock<ICurrencyService>(MockBehavior.Strict);
        Assert.That(StorefrontCurrencyDisplay.Summary(service.Object, summary), Is.EqualTo(summary));
        Assert.That(StorefrontCurrencyDisplay.GiftCard(service.Object,
            new CartGiftCardDto(1, "****", null, null)).CurrencyCode, Is.Null);
    }

    [Test]
    public void Lines_gift_cards_and_totals_use_working_currency_once()
    {
        var currencies = CreateService();
        var line = new CartLinePricingDto("IRR", 10001m, 12000m, 20002m, 3998m, true);
        Assert.That(StorefrontCurrencyDisplay.Line(currencies, line),
            Is.EqualTo(new CartLinePricingDto("IRT", 1000.1m, 1200m, 2000.2m, 399.8m, true)));
        Assert.That(line.UnitPrice, Is.EqualTo(10001m));
        var gift = new CartGiftCardDto(1, "****1234", 125m, null);
        Assert.That(StorefrontCurrencyDisplay.GiftCard(currencies, gift),
            Is.EqualTo(new CartGiftCardDto(1, "****1234", 12.5m, null) { CurrencyCode = "IRT" }));
        Assert.That(StorefrontCurrencyDisplay.Total(currencies, new CartTotalDto(null, 0m, "IRR")),
            Is.EqualTo(new CartTotalDto(null, 0m, "IRT")));
    }

    [Test]
    public void Shipping_observation_uses_working_currency_but_keeps_native_rate()
    {
        var currencies = CreateService();
        var native = new CheckoutShippingOptionDto(1, "Provider", "Shipping", "", 10001m);
        var quote = StorefrontCurrencyDisplay.Shipping(currencies, native);
        Assert.That(quote.Rate, Is.EqualTo(1000.1m));
        Assert.That(quote.CurrencyCode, Is.EqualTo("IRT"));
        var input = new CheckoutShippingSelectionRequest { CurrencyCode = quote.CurrencyCode, ObservedRate = quote.Rate };
        Assert.That(StorefrontCurrencyDisplay.MatchesShipping(currencies, native, input), Is.True);
        input.CurrencyCode = "IRR";
        Assert.That(StorefrontCurrencyDisplay.MatchesShipping(currencies, native, input), Is.False);
        input.CurrencyCode = "IRT";
        input.ObservedRate = native.Rate;
        Assert.That(StorefrontCurrencyDisplay.MatchesShipping(currencies, native, input), Is.False);
        Assert.That(native.Rate, Is.EqualTo(10001m));
    }

    [Test]
    public void Confirmation_validates_client_observation_and_returns_native_total()
    {
        var currencies = CreateService();
        var native = new CheckoutReviewDto(Guid.NewGuid(), 5, "IRR", 1500001m, "fingerprint", true);
        var quote = StorefrontCurrencyDisplay.Review(currencies, native);
        Assert.That(quote.CurrencyCode, Is.EqualTo("IRT"));
        Assert.That(quote.PayableTotal, Is.EqualTo(150000.1m));
        var input = new ConfirmCheckoutRequest { Revision = 5, CurrencyCode = quote.CurrencyCode,
            ExpectedOrderTotal = quote.PayableTotal, CartFingerprint = quote.CartFingerprint, AcceptTerms = true };
        Assert.That(StorefrontCurrencyDisplay.AcceptedPrimaryTotal(currencies, native, input), Is.EqualTo(1500001m));
        input.ExpectedOrderTotal = 150000m;
        Assert.That(StorefrontCurrencyDisplay.AcceptedPrimaryTotal(currencies, native, input), Is.Null);
        input.ExpectedOrderTotal = quote.PayableTotal;
        input.CurrencyCode = "IRR";
        Assert.That(StorefrontCurrencyDisplay.AcceptedPrimaryTotal(currencies, native, input), Is.Null);
        input.CurrencyCode = "IRT";
        input.CartFingerprint = "different";
        Assert.That(StorefrontCurrencyDisplay.AcceptedPrimaryTotal(currencies, native, input), Is.Null);
    }

    [Test]
    public void Required_and_optional_amounts_use_native_conversion_without_rounding()
    {
        var currencies = CreateService();
        var result = StorefrontCurrencyDisplay.Line(currencies,
            new CartLinePricingDto("IRR", 1m, null, 3m, 0m, true));

        Assert.That(result.UnitPrice, Is.EqualTo(0.1m));
        Assert.That(result.LineTotal, Is.EqualTo(0.3m));
        Assert.That(result.RegularUnitPrice, Is.Null);
        Assert.That(result.DiscountAmount, Is.Zero);

        var mock = Mock.Get(currencies);
        mock.Verify(x => x.ConvertToWorkingCurrency(1m), Times.Once);
        mock.Verify(x => x.ConvertToWorkingCurrency(3m), Times.Once);
        // Currency-code lookup and zero discount each use the native zero conversion.
        mock.Verify(x => x.ConvertToWorkingCurrency(0m), Times.Exactly(2));
        mock.Verify(x => x.ConvertToWorkingCurrency(It.IsAny<decimal>()), Times.Exactly(4));
    }

    [Test]
    public void Same_working_and_primary_currency_does_not_change_amount()
    {
        Assert.That(StorefrontCurrencyDisplay.Amount(CreateService(true), 125m), Is.EqualTo(125m));
        Assert.That(StorefrontCurrencyDisplay.Code(CreateService(true)), Is.EqualTo("IRR"));
    }

    [Test]
    public void Price_aliases_distinguish_unit_from_line_discount_without_reconversion()
    {
        var catalog = new PriceDto(37, "IRT", 1000.1m, 1200m, 199.9m) { PricingQuantity = 2 };
        Assert.That(catalog.UnitPrice, Is.EqualTo(catalog.FinalPrice));
        Assert.That(catalog.RegularUnitPrice, Is.EqualTo(catalog.RegularPrice));
        Assert.That(catalog.UnitDiscountAmount, Is.EqualTo(199.9m));
        var quote = new ProductQuotePricingDto("IRT", 1000.1m, 1200m, 2000.2m, 399.8m, true);
        var cart = StorefrontCurrencyDisplay.Line(CreateService(),
            new CartLinePricingDto("IRR", 10001m, 12000m, 20002m, 3998m, true));
        Assert.That(quote.CurrencyCode, Is.EqualTo(cart.CurrencyCode));
        Assert.That(quote.LineDiscountAmount, Is.EqualTo(cart.LineDiscountAmount));
        Assert.That(quote.LineTotal, Is.EqualTo(cart.LineTotal));
        Assert.That(quote.UnitPrice, Is.EqualTo(cart.UnitPrice));
        Assert.That(cart.LineDiscountAmount, Is.EqualTo(399.8m));
    }

    [Test]
    public void Public_monetary_dtos_have_no_duplicate_display_object()
    {
        foreach (var type in new[] { typeof(CartLinePricingDto), typeof(CartSummaryDto), typeof(CartGiftCardDto),
            typeof(CartTotalDto), typeof(CheckoutShippingOptionDto), typeof(CheckoutReviewDto), typeof(OrderDto),
            typeof(OrderLineDto), typeof(OrderFinancialsDto), typeof(OrderPaymentStatusDto) })
            Assert.That(type.GetProperties().Select(x => x.Name), Does.Not.Contain("Display"), type.Name);
    }
}
