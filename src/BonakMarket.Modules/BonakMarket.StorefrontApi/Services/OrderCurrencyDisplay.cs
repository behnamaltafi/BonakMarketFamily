#nullable enable
using BonakMarket.Core.Common;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

// No current store rate or rounding is applied to historical amounts.
internal sealed class OrderCurrencyDisplay
{
    private readonly Currency? _currency;
    private readonly decimal _rate;

    private OrderCurrencyDisplay(string? currencyCode, decimal rate)
    {
        _currency = string.IsNullOrWhiteSpace(currencyCode) || rate <= 0m
            ? null : new Currency { CurrencyCode = currencyCode };
        _rate = rate;
    }

    internal static OrderCurrencyDisplay Create(string? currencyCode, decimal rate)
        => new(currencyCode, rate);

    internal decimal? Amount(decimal? amount)
        => _currency == null || !amount.HasValue ? null : new Money(amount.Value, _currency).Exchange(_rate).Amount;

    internal OrderLineDto Line(OrderLineDto line)
        => line with
        {
            CurrencyCode = _currency?.CurrencyCode,
            UnitPriceInclTax = Amount(line.UnitPriceInclTax), PriceInclTax = Amount(line.PriceInclTax),
            UnitPriceExclTax = Amount(line.UnitPriceExclTax), PriceExclTax = Amount(line.PriceExclTax),
            DiscountAmountInclTax = Amount(line.DiscountAmountInclTax),
            DiscountAmountExclTax = Amount(line.DiscountAmountExclTax)
        };

    internal OrderFinancialsDto Financials(OrderFinancialsDto f)
        => f with
        {
            SubtotalInclTax = Amount(f.SubtotalInclTax), SubtotalExclTax = Amount(f.SubtotalExclTax),
            SubtotalDiscountInclTax = Amount(f.SubtotalDiscountInclTax), SubtotalDiscountExclTax = Amount(f.SubtotalDiscountExclTax),
            ShippingInclTax = Amount(f.ShippingInclTax), ShippingExclTax = Amount(f.ShippingExclTax),
            PaymentFeeInclTax = Amount(f.PaymentFeeInclTax), PaymentFeeExclTax = Amount(f.PaymentFeeExclTax),
            Tax = Amount(f.Tax), OrderDiscount = Amount(f.OrderDiscount), CreditBalance = Amount(f.CreditBalance),
            GiftCardAmount = Amount(f.GiftCardAmount), Rounding = Amount(f.Rounding),
            Total = Amount(f.Total), RefundedAmount = Amount(f.RefundedAmount)
        };
}
