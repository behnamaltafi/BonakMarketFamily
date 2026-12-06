#nullable enable
using BonakMarket.Core.Common.Services;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

// Convert native primary amounts once at the customer transport boundary.
internal static class StorefrontCurrencyDisplay
{
    internal static decimal? Amount(ICurrencyService currencies, decimal? baseAmount)
        => baseAmount.HasValue ? currencies.ConvertToWorkingCurrency(baseAmount.Value).Amount : null;

    internal static string Code(ICurrencyService currencies)
        => currencies.ConvertToWorkingCurrency(0m).Currency.CurrencyCode;

    internal static CartLinePricingDto Line(ICurrencyService currencies, CartLinePricingDto line)
        => line with
        {
            CurrencyCode = Code(currencies), UnitPrice = Amount(currencies, line.UnitPrice)!.Value,
            RegularUnitPrice = Amount(currencies, line.RegularUnitPrice),
            LineTotal = Amount(currencies, line.LineTotal)!.Value,
            DiscountAmount = Amount(currencies, line.DiscountAmount)!.Value
        };

    internal static CartSummaryDto Summary(ICurrencyService currencies, CartSummaryDto summary)
    {
        if (summary.CurrencyCode == null) return summary;
        return summary with
        {
            CurrencyCode = Code(currencies),
            SubTotal = Amount(currencies, summary.SubTotal),
            SubTotalDiscountAmount = Amount(currencies, summary.SubTotalDiscountAmount),
            SubTotalAfterDiscount = Amount(currencies, summary.SubTotalAfterDiscount),
            OrderDiscountAmount = Amount(currencies, summary.OrderDiscountAmount),
            ShippingAmount = Amount(currencies, summary.ShippingAmount),
            TaxAmount = Amount(currencies, summary.TaxAmount),
            GiftCardAmount = Amount(currencies, summary.GiftCardAmount),
            RewardPointsAmount = Amount(currencies, summary.RewardPointsAmount),
            CreditBalanceAmount = Amount(currencies, summary.CreditBalanceAmount),
            EstimatedTotal = Amount(currencies, summary.EstimatedTotal),
            PayableTotal = Amount(currencies, summary.PayableTotal)
        };
    }

    internal static CartGiftCardDto GiftCard(ICurrencyService currencies, CartGiftCardDto card)
        => card.UsableAmount == null && card.AppliedAmount == null ? card : card with
        {
            CurrencyCode = Code(currencies), UsableAmount = Amount(currencies, card.UsableAmount),
            AppliedAmount = Amount(currencies, card.AppliedAmount)
        };

    internal static CartTotalDto Total(ICurrencyService currencies, CartTotalDto total)
        => total with
        {
            CurrencyCode = Code(currencies), Total = Amount(currencies, total.Total),
            DiscountAmount = Amount(currencies, total.DiscountAmount)!.Value
        };

    internal static CheckoutShippingOptionDto Shipping(ICurrencyService currencies, CheckoutShippingOptionDto option)
        => option with { CurrencyCode = Code(currencies), Rate = Amount(currencies, option.Rate)!.Value };

    internal static CheckoutReviewDto Review(ICurrencyService currencies, CheckoutReviewDto review)
        => review with { CurrencyCode = Code(currencies), PayableTotal = Amount(currencies, review.PayableTotal)!.Value };

    internal static bool MatchesShipping(ICurrencyService currencies, CheckoutShippingOptionDto native, CheckoutShippingSelectionRequest input)
    {
        var quote = Shipping(currencies, native);
        return input.CurrencyCode == quote.CurrencyCode && input.ObservedRate == quote.Rate;
    }

    // Validate the observed working amount against the native server quote, then
    // return the original primary total, never an amount supplied by the client.
    internal static decimal? AcceptedPrimaryTotal(ICurrencyService currencies, CheckoutReviewDto native, ConfirmCheckoutRequest input)
    {
        var quote = Review(currencies, native);
        return input.CurrencyCode == quote.CurrencyCode && input.ExpectedOrderTotal == quote.PayableTotal &&
            input.CartFingerprint == quote.CartFingerprint && input.Revision == quote.Revision
            ? native.PayableTotal : null;
    }
}
