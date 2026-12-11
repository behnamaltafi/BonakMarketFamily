using BonakMarket.Core.Checkout.Attributes;
using BonakMarket.Core.Checkout.Cart;
using BonakMarket.Core.Checkout.Cart.Events;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Identity;
using BonakMarket.Events;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Revalidates the prepared checkout and obtains the authoritative native quote before confirmation.</summary>
public sealed class CheckoutReviewService(StorefrontRequestContext request, CheckoutDraftStore drafts,
    CheckoutSessionState sessionState, CheckoutAddressChecks addressChecks, IShoppingCartService carts,
    CheckoutDeliveryService deliveryScheduling, OfflineCheckoutEligibility offlineEligibility,
    CheckoutOptions checkoutOptions, IEventPublisher events, IOrderProcessingService processing,
    IOrderCalculationService calculations, ICurrencyService currencies)
{
    internal async Task<CheckoutReviewResult> GetAsync(Guid id, int? revision, CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null || draft.Id != id) return new(ErrorStatus: 404, ErrorCode: "checkout_session_not_found");
        if (draft.ExpiresAt <= DateTime.UtcNow || revision.HasValue && revision != draft.Revision)
            return new(ErrorStatus: 409, ErrorCode: "stale_checkout_revision");
        if (draft.PreparedCartFingerprint == null || !sessionState.NativeSelectionsMatch(draft) ||
            draft.PreparedCartFingerprint != await sessionState.RawCartFingerprint(ct) || !await addressChecks.AddressesCurrent(draft, ct))
            return new(ErrorStatus: 409, ErrorCode: "checkout_review_stale");
        var native = await carts.GetCartAsync(request.Customer, ShoppingCartType.ShoppingCart, request.StoreId);
        if (!await deliveryScheduling.IsCompleteAsync(draft, ct)) return new(ErrorStatus: 409, ErrorCode: "delivery_slot_required_or_expired");
        if (!await offlineEligibility.SupportsAsync(native, draft)) return new(ErrorStatus: 409, ErrorCode: "checkout_requires_browser");
        if (native.IsShippingRequired)
        {
            var offered = await checkoutOptions.QuoteShipping(native, draft.ShippingAddressId!.Value, ct);
            if (offered?.Count(x => x.Id == draft.Shipping!.Id &&
                string.Equals(x.Provider, draft.Shipping.Provider, StringComparison.OrdinalIgnoreCase) &&
                x.Rate == draft.Shipping.Rate) != 1) return new(ErrorStatus: 409, ErrorCode: "shipping_rate_changed");
        }
        var warnings = new List<string>();
        var validating = new ValidatingCartEvent(native, warnings);
        await events.PublishAsync(validating);
        if (validating.Result != null || warnings.Count > 0) return new(ErrorStatus: 422, ErrorCode: "checkout_native_validation_failed");
        var payment = new ProcessPaymentRequest { CustomerId = request.Customer.Id, StoreId = request.StoreId,
            OrderGuid = id, PaymentMethodSystemName = draft.Payment!.SystemName,
            DeliveryReservationId = draft.DeliveryReservationId, DeliveryReservationVersion = draft.DeliveryReservationVersion };
        var (validationWarnings, _) = await processing.ValidateOrderPlacementAsync(payment, customer: request.Customer);
        if (validationWarnings.Count > 0)
        {
            return new(ErrorStatus: 422, ErrorCode: "checkout_native_validation_failed", Warnings: validationWarnings);
        }
        var total = await calculations.GetShoppingCartTotalAsync(native, new ShoppingCartTotalOptions { UseRequestCache = false });
        if (total.Total == null) return new(ErrorStatus: 422, ErrorCode: "checkout_total_unavailable");
        // Use the denomination attached to the actual calculated Money, not the
        // customer's display currency or an independently inferred current setting.
        var baseCurrencyCode = total.Total.Value.Currency?.CurrencyCode;
        if (string.IsNullOrWhiteSpace(baseCurrencyCode) || baseCurrencyCode != currencies.PrimaryCurrency?.CurrencyCode)
            return new(ErrorStatus: 409, ErrorCode: "checkout_currency_changed");
        if (OnlineCheckoutPolicy.IsSupported(draft.Payment?.SystemName) &&
            !OnlineCheckoutPolicy.IsValidAmount(total.Total.Value.Amount, baseCurrencyCode))
            return new(ErrorStatus: 422, ErrorCode: "online_payment_requires_whole_rial_total");
        return new(draft, new CheckoutReviewDto(id, draft.Revision, baseCurrencyCode,
            total.Total.Value.Amount, draft.PreparedCartFingerprint, true)
        {
            DeliverySelection = await deliveryScheduling.SelectedAsync(draft, ct)
        });
    }
}
