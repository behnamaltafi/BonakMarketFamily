#nullable enable

using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Native review outcome and existing failure details, mapped to HTTP by the controller.</summary>
internal sealed record CheckoutReviewResult(CheckoutDraft? Draft = null, CheckoutReviewDto? Review = null,
    int ErrorStatus = 0, string? ErrorCode = null, IList<string>? Warnings = null);
