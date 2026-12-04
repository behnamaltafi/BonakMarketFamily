#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>A display-only amount in the current working currency.</summary>
public sealed record CurrencyAmountDto(string CurrencyCode, decimal Amount);

/// <summary>Display-only projection of native cart line prices.</summary>
public sealed record CartLineDisplayDto(string CurrencyCode, decimal UnitPrice, decimal? RegularUnitPrice,
    decimal LineTotal, decimal DiscountAmount);

/// <summary>Display-only projection of native cart monetary totals. Null remains unknown.</summary>
public sealed record CartSummaryDisplayDto(string CurrencyCode, decimal? SubTotal, decimal? SubTotalDiscountAmount,
    decimal? SubTotalAfterDiscount, decimal? OrderDiscountAmount, decimal? ShippingAmount, decimal? TaxAmount,
    decimal? GiftCardAmount, decimal? RewardPointsAmount, decimal? CreditBalanceAmount,
    decimal? EstimatedTotal, decimal? PayableTotal);

/// <summary>Display-only gift card amounts.</summary>
public sealed record CartGiftCardDisplayDto(string CurrencyCode, decimal? UsableAmount, decimal? AppliedAmount);

/// <summary>Display-only totals; the original amounts remain in primary currency.</summary>
public sealed record CartTotalDisplayDto(string CurrencyCode, decimal? Total, decimal DiscountAmount);
