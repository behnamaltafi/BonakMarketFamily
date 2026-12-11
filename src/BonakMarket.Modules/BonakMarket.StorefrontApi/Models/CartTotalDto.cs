namespace BonakMarket.StorefrontApi.Models;

/// <summary>Legacy compact estimate in working currency. Use the full cart summary for checkout decisions.</summary>
public sealed record CartTotalDto(decimal? Total, decimal DiscountAmount, string CurrencyCode);
