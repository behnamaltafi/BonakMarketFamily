#nullable enable
namespace BonakMarket.StorefrontApi.Models;

public sealed record OrderStatusDto(int Id, string Code, string Title);
public sealed record OrderProductPreviewDto(int ProductId, string? Name, string? ImageUrl)
{
    public string? Sku { get; init; }
    public int? MediaFileId { get; init; }
    public string? ThumbnailUrl { get; init; }
    public string? LargeImageUrl { get; init; }
    public string? OriginalImageUrl { get; init; }
}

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

public sealed record OrderAddressDto(int Id, string? FirstName, string? LastName, string? Company,
    string? Country, string? StateProvince, string? City, string? Address1, string? Address2,
    string? ZipPostalCode, string? PhoneNumber, string? Email,
    int? CityId = null, decimal? Latitude = null, decimal? Longitude = null);

/// <summary>API capabilities, not administrator permissions. Browser actions require a native browser login.</summary>
public sealed record OrderActionsDto(bool CanReorder, bool CanCancel, bool CanReturn,
    bool CanRetryPayment, bool CanDownloadInvoice, bool RequiresBrowserSession);

public sealed record OrderPaymentStatusDto(int OrderId, OrderStatusDto OrderStatus, OrderStatusDto PaymentStatus,
    bool IsPaid, DateTime? PaidDateUtc, DateTime UpdatedOnUtc, decimal? OrderTotal, decimal? RefundedAmount,
    string? CustomerCurrencyCode, decimal CurrencyRate, bool CanRetryPayment,
    bool RequiresBrowserSession, string? BrowserPaymentUrl)
{
    /// <summary>Historical order currency, not the gateway attempt denomination.</summary>
    public string? CurrencyCode => OrderTotal.HasValue ? CustomerCurrencyCode : null;
}
