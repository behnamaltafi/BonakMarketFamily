using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Attributes;
using BonakMarket.Core.Checkout.Cart;
using BonakMarket.Core.Checkout.Cart.Events;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Data;
using BonakMarket.Events;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Prepares native checkout selections and validates a fresh native quote.</summary>
public sealed class CheckoutReviewService(SmartDbContext db, StorefrontRequestContext request,
    IShoppingCartService carts, IShippingService shipping, IConfiguration configuration,
    IOrderCalculationService calculations, IOrderProcessingService processing,
    ICurrencyService currencies, IEventPublisher events, CheckoutDraftStore drafts,
    CheckoutSessionState sessionState, CheckoutOptions checkoutOptions,
    CheckoutAddressChecks addressChecks, OfflineCheckoutEligibility offlineEligibility,
    CheckoutDeliveryService deliveryScheduling)
{
    private bool OfflineEnabled => configuration.GetValue<bool>("StorefrontApi:EnableOfflineCheckout") && db.DataProvider.ProviderType == DbSystemType.SqlServer;
    internal bool NativeCheckoutEnabled => OfflineEnabled ||
        (db.DataProvider.ProviderType == DbSystemType.SqlServer && OnlineCheckoutPolicy.AnyReleased &&
            configuration.GetValue<bool>("StorefrontApi:EnableOnlineCheckout"));

    internal bool CanPlaceWith(string systemName) => OnlineCheckoutPolicy.IsSupported(systemName)
        ? db.DataProvider.ProviderType == DbSystemType.SqlServer && OnlineCheckoutPolicy.IsEnabled(configuration, systemName)
        : OfflineEnabled;

    /// <summary>
    /// Copies validated selections into native checkout state while the caller owns the draft mutation lock.
    /// Returns null if the selected shipping rate has changed.
    /// </summary>
    internal async Task<CheckoutReviewPreparedDto> PrepareNativeSelectionsAsync(CheckoutDraft draft, ShoppingCart native, CancellationToken ct)
    {
        var billing = draft.BillingAddressId.HasValue ? await addressChecks.GetOwnedAddressAsync(draft.BillingAddressId.Value, ct) : null;
        var delivery = draft.ShippingAddressId.HasValue ? await addressChecks.GetOwnedAddressAsync(draft.ShippingAddressId.Value, ct) : null;
        ShippingOption selected = null;
        if (native.IsShippingRequired)
        {
            var response = await shipping.GetShippingOptionsAsync(native, delivery, storeId: request.StoreId);
            var matches = response.ShippingOptions.Where(x => x.ShippingMethodId == draft.Shipping.Id &&
                string.Equals(x.ShippingRateComputationMethodSystemName, draft.Shipping.Provider, StringComparison.OrdinalIgnoreCase) &&
                x.Rate == draft.Shipping.Rate).ToList();
            if (matches.Count != 1) return null;
            selected = matches[0];
        }
        // Attach only previously validated customer-owned addresses through the tracked context.
        var customer = request.Customer;
        customer.BillingAddress = billing == null ? null : await db.Set<Address>().FirstAsync(x => x.Id == billing.Id, ct);
        customer.ShippingAddress = delivery == null ? null : await db.Set<Address>().FirstAsync(x => x.Id == delivery.Id, ct);
        var ga = customer.GenericAttributes;
        ga.SelectedShippingOption = selected;
        ga.OfferedShippingOptions = selected == null ? null : new List<ShippingOption> { selected };
        ga.SelectedPaymentMethod = draft.Payment.SystemName;
        ga.CheckoutOrderData = null;
        var next = (draft with { PreparedCartFingerprint = await sessionState.GetRawCartFingerprintAsync(ct) }).Advance();
        await drafts.SaveAsync(next, ct);
        return new CheckoutReviewPreparedDto(next.Id, next.Revision);
    }

    internal async Task<CheckoutReviewResult> GetReviewAsync(Guid id, int? revision, CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null || draft.Id != id) return Failure(404, "checkout_session_not_found");
        if (draft.ExpiresAt <= DateTime.UtcNow || revision.HasValue && revision != draft.Revision)
            return Failure(409, "stale_checkout_revision");
        if (draft.PreparedCartFingerprint == null || !sessionState.NativeSelectionsMatch(draft) ||
            draft.PreparedCartFingerprint != await sessionState.GetRawCartFingerprintAsync(ct) || !await addressChecks.AreAddressesCurrentAsync(draft, ct))
            return Failure(409, "checkout_review_stale");
        var native = await carts.GetCartAsync(request.Customer, ShoppingCartType.ShoppingCart, request.StoreId);
        if (!await deliveryScheduling.IsCompleteAsync(draft, ct)) return Failure(409, "delivery_slot_required_or_expired");
        if (!CanPlaceWith(draft.Payment?.SystemName)) return Failure(409, "native_checkout_disabled");
        if (!await offlineEligibility.SupportsAsync(native, draft)) return Failure(409, "checkout_requires_browser");
        if (native.IsShippingRequired)
        {
            var offered = await checkoutOptions.QuoteShippingAsync(native, draft.ShippingAddressId.Value, ct);
            if (offered?.Count(x => x.Id == draft.Shipping.Id &&
                string.Equals(x.Provider, draft.Shipping.Provider, StringComparison.OrdinalIgnoreCase) &&
                x.Rate == draft.Shipping.Rate) != 1) return Failure(409, "shipping_rate_changed");
        }
        var warnings = new List<string>();
        var validating = new ValidatingCartEvent(native, warnings);
        await events.PublishAsync(validating);
        if (validating.Result != null || warnings.Count > 0) return Failure(422, "checkout_native_validation_failed");
        var payment = new ProcessPaymentRequest { CustomerId = request.Customer.Id, StoreId = request.StoreId,
            OrderGuid = id, PaymentMethodSystemName = draft.Payment.SystemName,
            DeliveryReservationId = draft.DeliveryReservationId, DeliveryReservationVersion = draft.DeliveryReservationVersion };
        var (validationWarnings, _) = await processing.ValidateOrderPlacementAsync(payment, customer: request.Customer);
        if (validationWarnings.Count > 0)
        {
            return Failure(422, "checkout_native_validation_failed", validationWarnings);
        }
        var total = await calculations.GetShoppingCartTotalAsync(native, new ShoppingCartTotalOptions { UseRequestCache = false });
        if (total.Total == null) return Failure(422, "checkout_total_unavailable");
        // Use the denomination attached to the actual calculated Money, not the
        // customer's display currency or an independently inferred current setting.
        var baseCurrencyCode = total.Total.Value.Currency?.CurrencyCode;
        if (string.IsNullOrWhiteSpace(baseCurrencyCode) || baseCurrencyCode != currencies.PrimaryCurrency?.CurrencyCode)
            return Failure(409, "checkout_currency_changed");
        if (OnlineCheckoutPolicy.IsSupported(draft.Payment?.SystemName) &&
            !OnlineCheckoutPolicy.IsValidAmount(total.Total.Value.Amount, baseCurrencyCode))
            return Failure(422, "online_payment_requires_whole_rial_total");
        return new(draft, new CheckoutReviewDto(id, draft.Revision, baseCurrencyCode,
            total.Total.Value.Amount, draft.PreparedCartFingerprint, true)
        {
            DeliverySelection = await deliveryScheduling.SelectedAsync(draft, ct)
        });
    }

    private static CheckoutReviewResult Failure(int status, string code, IList<string> warnings = null)
        => new(ErrorStatus: status, ErrorCode: code, Warnings: warnings);
}
