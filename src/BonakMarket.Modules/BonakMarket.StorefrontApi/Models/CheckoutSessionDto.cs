#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

/// <summary>Resumable checkout selections. The delivery selection references a separate provisional hold; never a payment authorization.</summary>
public sealed record CheckoutSessionDto(Guid Id, int Revision, string CartRevision, string Status,
    string CurrentStep, IReadOnlyList<string> CompletedSteps, DateTime ExpiresAt,
    bool BillingRequired, bool ShippingRequired, bool PaymentSelectionRequired,
    int? BillingAddressId, int? ShippingAddressId, int? DefaultBillingAddressId, int? DefaultShippingAddressId,
    CheckoutShippingOptionDto? ShippingMethod, CheckoutPaymentOptionDto? PaymentMethod,
    CartSummaryDto CartPreview, bool ReadyForReview, bool CanConfirm, IReadOnlyList<string> Blockers,
    IReadOnlyList<string> Warnings, bool RequiresBrowserSession, string BrowserCheckoutUrl)
{
    public bool DeliverySelectionRequired { get; init; }
    public bool DeliverySchedulingEnabled { get; init; }
    public CheckoutDeliverySelectionDto? DeliverySelection { get; init; }
}
