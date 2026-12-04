#nullable enable
using BonakMarket.Core.Common.Services;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

// Native currency conversion at the transport boundary only. Never use these
// display values as inputs to cart writes, shipping selection or order placement.
internal static class StorefrontCurrencyDisplay
{
    internal static decimal? Amount(ICurrencyService currencies, decimal? baseAmount)
        => baseAmount.HasValue ? currencies.ConvertToWorkingCurrency(baseAmount.Value).Amount : null;

    internal static CurrencyAmountDto Money(ICurrencyService currencies, decimal baseAmount)
    {
        var converted = currencies.ConvertToWorkingCurrency(baseAmount);
        return new(converted.Currency.CurrencyCode, converted.Amount);
    }

    private static string Code(ICurrencyService currencies) => Money(currencies, 0m).CurrencyCode;

    internal static CartLinePricingDto Line(ICurrencyService currencies, CartLinePricingDto line)
        => line with
        {
            Display = new(Code(currencies), Amount(currencies, line.UnitPrice)!.Value,
                Amount(currencies, line.RegularUnitPrice), Amount(currencies, line.LineTotal)!.Value,
                Amount(currencies, line.DiscountAmount)!.Value)
        };

    internal static CartSummaryDto Summary(ICurrencyService currencies, CartSummaryDto summary)
    {
        if (summary.CurrencyCode == null) return summary;
        return summary with
        {
            Display = new(Code(currencies), Amount(currencies, summary.SubTotal),
                Amount(currencies, summary.SubTotalDiscountAmount), Amount(currencies, summary.SubTotalAfterDiscount),
                Amount(currencies, summary.OrderDiscountAmount), Amount(currencies, summary.ShippingAmount),
                Amount(currencies, summary.TaxAmount), Amount(currencies, summary.GiftCardAmount),
                Amount(currencies, summary.RewardPointsAmount), Amount(currencies, summary.CreditBalanceAmount),
                Amount(currencies, summary.EstimatedTotal), Amount(currencies, summary.PayableTotal))
        };
    }

    internal static CartGiftCardDto GiftCard(ICurrencyService currencies, CartGiftCardDto card)
        => card.UsableAmount == null && card.AppliedAmount == null ? card : card with
        {
            Display = new(Code(currencies), Amount(currencies, card.UsableAmount), Amount(currencies, card.AppliedAmount))
        };

    internal static CartTotalDto Total(ICurrencyService currencies, CartTotalDto total)
        => total with
        {
            Display = new(Code(currencies), Amount(currencies, total.Total),
                Amount(currencies, total.DiscountAmount)!.Value)
        };

    internal static CheckoutShippingOptionDto Shipping(ICurrencyService currencies, CheckoutShippingOptionDto option)
        => option with
        {
            CurrencyCode = currencies.PrimaryCurrency.CurrencyCode,
            Display = Money(currencies, option.Rate)
        };

    internal static CheckoutReviewDto Review(ICurrencyService currencies, CheckoutReviewDto review)
        => review with { Display = Money(currencies, review.PayableTotal) };
}
