#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>
/// Active cart free-shipping progress. Amounts use the current working currency.
/// The threshold is exclusive; RemainingAmount measures distance to the boundary, not a guaranteed qualification amount.
/// CountryApplicable is null when a restricted threshold has no known shipping country.
/// IsFreeShipping is the native exemption for the persisted shipping address, not a final provider quote.
/// </summary>
public sealed record FreeShippingProgressDto(bool ThresholdEnabled, bool ShippingRequired, string? CurrencyCode,
    bool? TaxInclusive, decimal? ThresholdAmount, decimal? Subtotal, decimal? RemainingAmount,
    bool? ThresholdExceeded, bool? CountryApplicable, bool? IsFreeShipping);
