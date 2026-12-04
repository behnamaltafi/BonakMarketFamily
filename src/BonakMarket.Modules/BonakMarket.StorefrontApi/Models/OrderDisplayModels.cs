#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Historical order line amounts in the customer's currency at purchase time.</summary>
public sealed record OrderLineDisplayDto(string CurrencyCode, decimal UnitPriceInclTax, decimal PriceInclTax,
    decimal UnitPriceExclTax, decimal PriceExclTax, decimal DiscountAmountInclTax, decimal DiscountAmountExclTax);

/// <summary>Historical financial breakdown converted using the stored order rate.</summary>
public sealed record OrderFinancialsDisplayDto(string CurrencyCode, decimal SubtotalInclTax, decimal SubtotalExclTax,
    decimal SubtotalDiscountInclTax, decimal SubtotalDiscountExclTax, decimal ShippingInclTax, decimal ShippingExclTax,
    decimal PaymentFeeInclTax, decimal PaymentFeeExclTax, decimal Tax, decimal OrderDiscount,
    decimal CreditBalance, decimal GiftCardAmount, decimal Rounding, decimal Total, decimal RefundedAmount);

/// <summary>Historical payment amounts; not a new payment or refund authorization.</summary>
public sealed record OrderPaymentDisplayDto(string CurrencyCode, decimal OrderTotal, decimal RefundedAmount);
