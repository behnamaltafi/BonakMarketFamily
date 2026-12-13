#nullable enable
using System.Text.Json.Serialization;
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
    /// <summary>Stable next client action; review is separate from confirmation.</summary>
    public string NextAction { get; init; } = "restart";
    public bool ReviewPrepared { get; init; }
    public bool CanPrepareReview { get; init; }
    public bool CanReadReview { get; init; }
    /// <summary>Session to recover via GET confirmation, even when it differs from this draft.</summary>
    public Guid? ConfirmationSessionId { get; init; }

    /// <summary>Persian display messages corresponding to warnings, in the same order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? WarningMessages { get; init; }

    /// <summary>Persian display messages corresponding to the stable blocker codes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? BlockerMessages { get; init; }
}
