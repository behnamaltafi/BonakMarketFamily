#nullable enable
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Cart;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;
using BonakMarket.Data;
using BonakMarket.Core.Identity;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

public sealed class CheckoutSessionState(SmartDbContext db, StorefrontRequestContext request, CheckoutAddressChecks addressChecks, CheckoutDeliveryService deliveryScheduling,
    CheckoutAttemptStore attempts, OfflineCheckoutEligibility offlineEligibility, ICurrencyService currencies)
{

    internal async Task<string> RawCartFingerprint(CancellationToken ct)
    {
        var rows = await StorefrontScope.Cart(db, request.Customer, request.StoreId).AsNoTracking().OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.ProductId, x.Quantity, x.Active, x.ParentItemId, x.BundleItemId,
                x.RawAttributes, x.CustomerEnteredPrice, x.UpdatedOnUtc }).ToListAsync(ct);
        var ga = request.Customer.GenericAttributes;
        return CartSnapshotRevision.Create(new { Rows = rows, ga.DiscountCouponCode, ga.RawGiftCardCouponCodes,
            ga.RawCheckoutAttributes, ga.UseRewardPointsDuringCheckout, ga.UseCreditBalanceDuringCheckout,
            request.Customer.GuildId, request.Customer.Email });
    }

    internal bool NativeSelectionsMatch(CheckoutDraft draft)
    {
        var customer = request.Customer;
        var ga = customer.GenericAttributes;
        var option = ga.SelectedShippingOption;
        return customer.BillingAddressId == draft.BillingAddressId && customer.ShippingAddressId == draft.ShippingAddressId &&
            string.Equals(ga.SelectedPaymentMethod, draft.Payment?.SystemName, StringComparison.OrdinalIgnoreCase) &&
            (draft.Shipping == null ? option == null : option != null && CheckoutOptions.MatchesSelectedShipping(
                draft.Shipping, option.ShippingMethodId, option.ShippingRateComputationMethodSystemName, option.Rate));
    }

    internal static bool AddressesComplete(CheckoutDraft draft, ShoppingCart cart) =>
        (!cart.Requirements.HasFlag(CheckoutRequirements.BillingAddress) || draft.BillingAddressId.HasValue) &&
        (!cart.IsShippingRequired || draft.ShippingAddressId.HasValue);

    internal static bool ShippingComplete(CheckoutDraft draft, ShoppingCart cart) =>
        AddressesComplete(draft, cart) && (!cart.IsShippingRequired || draft.Shipping != null);

    internal static string NextAction(string step, bool ready, bool prepared, bool apiEligible, Guid? recoveryId)
    {
        if (recoveryId.HasValue) return "recoverConfirmation";
        if (!ready) return step;
        if (!apiEligible) return "browserCheckout";
        return prepared ? "readReview" : "prepareReview";
    }

    internal async Task<CheckoutSessionDto> ToResponseAsync(CheckoutDraft draft, CartStateDto state, ShoppingCart native, CancellationToken ct, Func<string> checkoutUrl)
    {
        var dto = await ToDto(draft, state, native, ct, checkoutUrl);
        var attempt = await attempts.ReadAsync(ct);
        Guid? recoveryId = attempt?.SessionId == draft.Id ||
            await attempts.RequiresReconciliationAsync(attempt, ct)
            ? attempt!.SessionId : null;
        if (recoveryId == null && await StorefrontScope.Orders(db, request.Customer, request.StoreId)
            .AsNoTracking().AnyAsync(x => x.OrderGuid == draft.Id, ct))
            recoveryId = draft.Id;

        bool prepared = draft.PreparedCartFingerprint != null;
        bool apiEligible = recoveryId == null && dto.ReadyForReview && draft.Payment != null &&
            db.DataProvider.ProviderType == DbSystemType.SqlServer && await offlineEligibility.SupportsAsync(native, draft);
        // Eligibility is not a quote: only GET review supplies a confirmable amount/fingerprint.
        return dto with
        {
            ShippingMethod = dto.ShippingMethod == null ? null : StorefrontCurrencyDisplay.Shipping(currencies, dto.ShippingMethod),
            ReviewPrepared = prepared,
            CanPrepareReview = apiEligible && !prepared,
            CanReadReview = apiEligible && prepared,
            RequiresBrowserSession = recoveryId == null && !apiEligible && dto.ReadyForReview,
            NextAction = NextAction(dto.CurrentStep, dto.ReadyForReview, prepared, apiEligible, recoveryId),
            ConfirmationSessionId = recoveryId
        };
    }

    internal async Task<CheckoutSessionDto> ToDto(CheckoutDraft draft, CartStateDto state, ShoppingCart native, CancellationToken ct, Func<string> checkoutUrl)
    {
        var blockers = state.Checkout.Blockers.ToList();
        var expired = draft.ExpiresAt <= DateTime.UtcNow;
        if (expired) blockers.Add("checkout_session_expired");
        if (draft.PreparedCartFingerprint == null
            ? !string.Equals(draft.CartRevision, state.Revision, StringComparison.Ordinal)
            : draft.PreparedCartFingerprint != await RawCartFingerprint(ct) || !NativeSelectionsMatch(draft))
            blockers.Add("checkout_cart_changed");
        if (!await addressChecks.AddressesCurrent(draft, ct)) blockers.Add("checkout_address_changed");
        var status = expired ? "expired" : blockers.Count > 0 ? "stale" : "inProgress";
        var completed = new List<string>();
        var needsBilling = native.Requirements.HasFlag(CheckoutRequirements.BillingAddress);
        var needsPayment = native.Requirements.HasFlag(CheckoutRequirements.Payment);
        var addressesComplete = AddressesComplete(draft, native);
        if (addressesComplete) completed.Add("addresses");
        var shippingComplete = ShippingComplete(draft, native);
        if (shippingComplete && native.IsShippingRequired) completed.Add("shippingMethod");
        var policy = shippingComplete && native.IsShippingRequired ? await deliveryScheduling.PolicyAsync(draft, ct) : null;
        var selection = shippingComplete && native.IsShippingRequired ? await deliveryScheduling.SelectedAsync(draft, ct) : null;
        bool deliveryRequired = policy?.IsSelectionRequired == true;
        bool deliveryComplete = !native.IsShippingRequired || selection != null ||
            (!deliveryRequired && !draft.DeliveryReservationId.HasValue && !draft.DeliverySlotId.HasValue);

        if (selection != null)
            completed.Add("deliverySlot");

        // A prepared review is immutable. An expired hold needs a new session,
        // not an edit operation that LoadCurrent would reject.
        if (!deliveryComplete && draft.PreparedCartFingerprint != null)
        {
            blockers.Add("delivery_slot_required_or_expired");
            status = expired ? "expired" : "stale";
        }

        bool paymentComplete = !needsPayment || draft.Payment != null;
        if (shippingComplete && deliveryComplete && needsPayment && paymentComplete) completed.Add("paymentMethod");
        bool ready = blockers.Count == 0 && shippingComplete && deliveryComplete && paymentComplete;
        var step = status != "inProgress" ? "restart" : !addressesComplete ? "addresses" :
            !shippingComplete ? "shippingMethod" : !deliveryComplete ? "deliverySlot" :
            !paymentComplete ? "paymentMethod" : "review";
        return new(draft.Id, draft.Revision, draft.CartRevision, ready ? (draft.PreparedCartFingerprint != null ? "reviewPrepared" : "readyForReview") : status, step,
            completed, draft.ExpiresAt, needsBilling, native.IsShippingRequired, needsPayment,
            draft.BillingAddressId, draft.ShippingAddressId, request.Customer.GenericAttributes.DefaultBillingAddressId,
            request.Customer.GenericAttributes.DefaultShippingAddressId, draft.Shipping, draft.Payment,
            state.Summary with { PayableTotal = null }, ready, false, blockers.Distinct().ToArray(),
            state.Warnings, true, checkoutUrl())
        {
            DeliverySchedulingEnabled = deliveryScheduling.IsSupported && policy != null,
            DeliverySelectionRequired = deliveryRequired,
            DeliverySelection = selection
        };
    }
}
