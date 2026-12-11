#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Historical amounts in CustomerCurrencyCode, not today's working currency. Null if historical currency metadata is invalid.</summary>
public sealed record OrderFinancialsDto(decimal? SubtotalInclTax, decimal? SubtotalExclTax,
    decimal? SubtotalDiscountInclTax, decimal? SubtotalDiscountExclTax,
    decimal? ShippingInclTax, decimal? ShippingExclTax, decimal? PaymentFeeInclTax, decimal? PaymentFeeExclTax,
    decimal? Tax, decimal? OrderDiscount, decimal? CreditBalance, decimal? GiftCardAmount,
    decimal? Rounding, decimal? Total, decimal? RefundedAmount, string? CustomerCurrencyCode, decimal CurrencyRate)
{
    /// <summary>Historical amount denomination, null if historical totals are unavailable.</summary>
    public string? CurrencyCode => Total.HasValue ? CustomerCurrencyCode : null;
}
