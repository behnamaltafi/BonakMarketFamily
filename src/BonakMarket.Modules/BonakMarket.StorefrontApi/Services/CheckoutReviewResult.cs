#nullable enable

using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

internal sealed record CheckoutReviewResult(CheckoutDraft? Draft = null, CheckoutReviewDto? Review = null,
    int? ErrorStatus = null, string? ErrorCode = null, IList<string>? Warnings = null);
