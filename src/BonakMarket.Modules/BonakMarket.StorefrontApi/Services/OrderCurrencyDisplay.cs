#nullable enable
using BonakMarket.Core.Common;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

// The historical currency code and rate belong to the order, not the current
// store or customer. Numeric DTOs do not need a currency lookup or formatting.
internal sealed class OrderCurrencyDisplay
{
    private readonly Currency _currency;
    private readonly decimal _rate;

    private OrderCurrencyDisplay(string currencyCode, decimal rate)
    {
        _currency = new Currency { CurrencyCode = currencyCode };
        _rate = rate;
    }

    internal static OrderCurrencyDisplay? Create(string? currencyCode, decimal rate)
        => string.IsNullOrWhiteSpace(currencyCode) || rate <= 0m
            ? null : new OrderCurrencyDisplay(currencyCode, rate);

    // Same native Money.Exchange operation used by ConvertToExchangeRate,
    // with an explicit historical code and no current-currency fallback.
    private decimal Convert(decimal amount) => new Money(amount, _currency).Exchange(_rate).Amount;

    internal CurrencyAmountDto Total(decimal amount) => new(_currency.CurrencyCode, Convert(amount));

    internal OrderLineDisplayDto Line(OrderLineDto line)
        => new(_currency.CurrencyCode, Convert(line.UnitPriceInclTax), Convert(line.PriceInclTax),
            Convert(line.UnitPriceExclTax), Convert(line.PriceExclTax), Convert(line.DiscountAmountInclTax),
            Convert(line.DiscountAmountExclTax));

    internal OrderFinancialsDisplayDto Financials(OrderFinancialsDto financials)
        => new(_currency.CurrencyCode, Convert(financials.SubtotalInclTax), Convert(financials.SubtotalExclTax),
            Convert(financials.SubtotalDiscountInclTax), Convert(financials.SubtotalDiscountExclTax),
            Convert(financials.ShippingInclTax), Convert(financials.ShippingExclTax),
            Convert(financials.PaymentFeeInclTax), Convert(financials.PaymentFeeExclTax),
            Convert(financials.Tax), Convert(financials.OrderDiscount), Convert(financials.CreditBalance),
            Convert(financials.GiftCardAmount), Convert(financials.Rounding), Convert(financials.Total),
            Convert(financials.RefundedAmount));

    internal OrderPaymentDisplayDto Payment(decimal total, decimal refunded)
        => new(_currency.CurrencyCode, Convert(total), Convert(refunded));
}
