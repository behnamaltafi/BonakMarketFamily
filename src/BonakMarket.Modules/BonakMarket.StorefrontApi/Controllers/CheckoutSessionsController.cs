#nullable enable
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Checkout.Attributes;
using Microsoft.AspNetCore.Mvc;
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
using BonakMarket.Core.Security;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.Threading;

namespace BonakMarket.StorefrontApi.Controllers;

/// <summary>Customer/store-scoped checkout preparation and opt-in native offline confirmation.</summary>
[Route("api/storefront/v1/checkout/sessions")]
[StorefrontPermission(StorefrontPermissions.Checkout)]
[StorefrontPermission(StorefrontPermissions.Cart)]
[StorefrontPermission(Permissions.Cart.AccessShoppingCart)]
[StorefrontPermission(Permissions.Catalog.DisplayPrice)]
public sealed class CheckoutSessionsController(SmartDbContext db, StorefrontRequestContext request,
    CartFacade cartFacade, IShoppingCartService carts, ICurrencyService currencies,
    CheckoutDraftStore drafts, CheckoutSessionState sessionState, CheckoutOptions checkoutOptions,
    CheckoutAddressChecks addressChecks, OfflineCheckoutEligibility offlineEligibility,
    CheckoutConfirmationService confirmationService, CheckoutReviewService reviewService, CheckoutDeliveryService deliveryScheduling) : StorefrontController
{
    /// <summary>Gets or sets the native contextual logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    private const int RevisionConflict = 409;
    // Scheduling is a shipping capability. Native placement and provider
    // eligibility remain enforced by the existing checkout gates.
    private bool DeliverySchedulingSupported => deliveryScheduling.IsSupported;

    private Task<ShoppingCart> GetNativeCartAsync() => carts.GetCartAsync(request.Customer, ShoppingCartType.ShoppingCart, request.StoreId);

    /// <summary>Creates or resumes the single current draft for this customer/store.</summary>
    [HttpPost]
    public async Task<ActionResult<CheckoutSessionDto>> Start(CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var state = await cartFacade.StateAsync(ct);
        if (!state.Checkout.CanStart)
        {
            var problem = new ProblemDetails { Status = 422, Title = "checkout_not_ready" };
            problem.Extensions["blockers"] = state.Checkout.Blockers;
            problem.Extensions["warnings"] = state.Warnings;
            return UnprocessableEntity(problem);
        }

        var native = await GetNativeCartAsync();
        var draft = drafts.Read();
        if (draft == null || draft.ExpiresAt <= DateTime.UtcNow || !await addressChecks.AreAddressesCurrentAsync(draft, ct) ||
            (draft.PreparedCartFingerprint != null && !await deliveryScheduling.IsCompleteAsync(draft, ct)) ||
            (draft.PreparedCartFingerprint == null ? !draft.IsCurrent(state.Revision, DateTime.UtcNow) :
                draft.PreparedCartFingerprint != await sessionState.GetRawCartFingerprintAsync(ct) || !sessionState.NativeSelectionsMatch(draft)))
        {
            if (draft != null && !await deliveryScheduling.ReleaseAsync(draft, ct))
                return Error(409, "delivery_reservation_conflict");
            draft = CheckoutDraft.Create(state.Revision, DateTime.UtcNow);
            await drafts.SaveAsync(draft, ct);
        }

        return Ok(await ToDtoAsync(draft, state, native, ct));
    }

    [HttpGet("current")]
    public async Task<ActionResult<CheckoutSessionDto>> Current(CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null) return Error(404, "checkout_session_not_found");
        return Ok(await ToDtoAsync(draft, await cartFacade.StateAsync(ct), await GetNativeCartAsync(), ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CheckoutSessionDto>> Get(Guid id, CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null || draft.Id != id) return Error(404, "checkout_session_not_found");
        return Ok(await ToDtoAsync(draft, await cartFacade.StateAsync(ct), await GetNativeCartAsync(), ct));
    }

    [HttpPut("{id:guid}/addresses")]
    public async Task<ActionResult<CheckoutSessionDto>> SetAddresses(Guid id, [FromBody] CheckoutAddressesRequest input, CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var loaded = await LoadCurrentAsync(id, input.Revision, ct);
        if (loaded.Error != null) return loaded.Error;
        var draft = loaded.Draft!;
        var native = loaded.Native!;
        var needsBilling = native.Requirements.HasFlag(CheckoutRequirements.BillingAddress);
        if (needsBilling != input.BillingAddressId.HasValue || native.IsShippingRequired != input.ShippingAddressId.HasValue)
            return Error(422, "checkout_addresses_required");

        var billing = input.BillingAddressId.HasValue ? await addressChecks.GetOwnedAddressAsync(input.BillingAddressId.Value, ct) : null;
        var delivery = input.ShippingAddressId.HasValue ? await addressChecks.GetOwnedAddressAsync(input.ShippingAddressId.Value, ct) : null;
        if ((input.BillingAddressId.HasValue && billing == null) || (input.ShippingAddressId.HasValue && delivery == null))
            return Error(404, "address_not_found");
        if ((billing != null && !await addressChecks.IsValidAddressAsync(billing, false)) || (delivery != null && !await addressChecks.IsValidAddressAsync(delivery, true)))
            return Error(422, "invalid_checkout_address");

        var billingFingerprint = CheckoutAddressChecks.AddressFingerprint(billing);
        var shippingFingerprint = CheckoutAddressChecks.AddressFingerprint(delivery);
        if (draft.DeliveryReservationId.HasValue && draft.BillingAddressId == billing?.Id && draft.ShippingAddressId == delivery?.Id &&
            draft.BillingFingerprint == billingFingerprint && draft.ShippingFingerprint == shippingFingerprint)
            return Ok(await ToDtoAsync(draft, loaded.Cart!, native, ct));

        if (!await deliveryScheduling.ReleaseAsync(draft, ct)) return Error(409, "delivery_reservation_conflict");
        var next = draft.WithAddresses(billing?.Id, delivery?.Id, billingFingerprint, shippingFingerprint).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(await ToDtoAsync(next, loaded.Cart!, native, ct));
    }

    [HttpGet("{id:guid}/shipping-options")]
    public async Task<ActionResult<IReadOnlyList<CheckoutShippingOptionDto>>> ShippingOptions(Guid id, CancellationToken ct)
    {
        var loaded = await LoadCurrentAsync(id, null, ct);
        if (loaded.Error != null) return loaded.Error;
        var draft = loaded.Draft!;
        var native = loaded.Native!;
        if (!native.IsShippingRequired) return Ok(Array.Empty<CheckoutShippingOptionDto>());
        if (!CheckoutSessionState.AddressesComplete(draft, native)) return Error(422, "checkout_addresses_required");
        var options = await checkoutOptions.QuoteShippingAsync(native, draft.ShippingAddressId!.Value, ct);
        if (options == null) return Error(422, "shipping_unavailable");
        return Ok(options.Select(x => StorefrontCurrencyDisplay.Shipping(currencies, x)).ToList());
    }

    [HttpPut("{id:guid}/shipping-method")]
    public async Task<ActionResult<CheckoutSessionDto>> SetShipping(Guid id, [FromBody] CheckoutShippingSelectionRequest input, CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var loaded = await LoadCurrentAsync(id, input.Revision, ct);
        if (loaded.Error != null) return loaded.Error;
        var draft = loaded.Draft!;
        var native = loaded.Native!;
        if (!native.IsShippingRequired) return Error(422, "shipping_not_required");
        if (!CheckoutSessionState.AddressesComplete(draft, native)) return Error(422, "checkout_addresses_required");
        var options = await checkoutOptions.QuoteShippingAsync(native, draft.ShippingAddressId!.Value, ct);
        var matches = options?.Where(x => x.Id == input.ShippingMethodId &&
            string.Equals(x.Provider, input.Provider, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches?.Count != 1) return Error(422, "shipping_option_unavailable");
        var option = matches[0];
        if (!StorefrontCurrencyDisplay.MatchesShipping(currencies, option, input))
            return Error(409, "shipping_rate_changed");

        if (draft.DeliveryReservationId.HasValue && draft.Shipping != null && draft.Shipping.Id == option.Id && draft.Shipping.Rate == option.Rate &&
            string.Equals(draft.Shipping.Provider, option.Provider, StringComparison.OrdinalIgnoreCase))
            return Ok(await ToDtoAsync(draft, loaded.Cart!, native, ct));

        if (!await deliveryScheduling.ReleaseAsync(draft, ct)) return Error(409, "delivery_reservation_conflict");
        var next = draft.WithShipping(option).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(await ToDtoAsync(next, loaded.Cart!, native, ct));
    }

    /// <summary>Lists delivery windows for the currently selected native shipping method.</summary>
    [HttpGet("{id:guid}/delivery-slots")]
    public Task<ActionResult<CheckoutDeliverySlotsDto>> DeliverySlots(Guid id, CancellationToken ct)
        => WithDeliveryErrorsAsync<CheckoutDeliverySlotsDto>(async () =>
        {
            if (!DeliverySchedulingSupported) return Error(409, "delivery_scheduling_unavailable");
            var loaded = await LoadCurrentAsync(id, null, ct);
            if (loaded.Error != null) return loaded.Error;
            var draft = loaded.Draft!;
            if (!await DeliveryShippingCurrentAsync(draft, loaded.Native!, ct))
                return Error(409, "shipping_option_unavailable");

            return Ok(await deliveryScheduling.AvailableAsync(draft, ct));
        });

    /// <summary>Holds or atomically replaces a delivery window; the client supplies no capacity or price.</summary>
    [HttpPut("{id:guid}/delivery-slot")]
    public Task<ActionResult<CheckoutSessionDto>> SetDeliverySlot(Guid id,
        [FromBody] CheckoutDeliverySlotRequest input, CancellationToken ct)
        => WithDeliveryErrorsAsync<CheckoutSessionDto>(async () =>
        {
            if (!DeliverySchedulingSupported) return Error(409, "delivery_scheduling_unavailable");
            await using var handle = await drafts.AcquireAsync(ct);
            await request.Customer.GenericAttributes.ReloadAsync();
            var loaded = await LoadCurrentAsync(id, input.Revision, ct);
            if (loaded.Error != null) return loaded.Error;
            var draft = loaded.Draft!;

            if (!await DeliveryShippingCurrentAsync(draft, loaded.Native!, ct))
                return Error(409, "shipping_option_unavailable");

            var reservation = await deliveryScheduling.TrySelectAsync(draft, input.DeliverySlotId, ct);
            if (reservation == null) return Error(409, "delivery_slot_unavailable");

            if (draft.DeliverySlotId == reservation.DeliverySlotId && draft.DeliveryReservationId == reservation.Id &&
                draft.DeliveryReservationVersion == reservation.Version)
                return Ok(await ToDtoAsync(draft, loaded.Cart!, loaded.Native!, ct));

            var next = draft.WithDelivery(reservation.DeliverySlotId, reservation.Id, reservation.Version).Advance();
            await drafts.SaveAsync(next, ct);
            return Ok(await ToDtoAsync(next, loaded.Cart!, loaded.Native!, ct));
        });

    /// <summary>Releases only the current provisional allocation and invalidates payment selection.</summary>
    [HttpDelete("{id:guid}/delivery-slot")]
    public Task<ActionResult<CheckoutSessionDto>> ClearDeliverySlot(Guid id, [FromQuery] int revision, CancellationToken ct)
        => WithDeliveryErrorsAsync<CheckoutSessionDto>(async () =>
        {
            await using var handle = await drafts.AcquireAsync(ct);
            await request.Customer.GenericAttributes.ReloadAsync();
            var loaded = await LoadCurrentAsync(id, revision, ct);
            if (loaded.Error != null) return loaded.Error;
            var draft = loaded.Draft!;
            if (!await deliveryScheduling.ReleaseAsync(draft, ct))
                return Error(409, "delivery_reservation_conflict");

            var next = draft.WithDelivery(null, null, null).Advance();
            await drafts.SaveAsync(next, ct);
            return Ok(await ToDtoAsync(next, loaded.Cart!, loaded.Native!, ct));
        });

    private async Task<ActionResult<T>> WithDeliveryErrorsAsync<T>(Func<Task<ActionResult<T>>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception ex) when (IsDeliveryConflict(ex))
        {
            Logger.LogWarning("Delivery scheduling operation conflicted: {ErrorType}", ex.GetType().Name);
            return Error(409, "delivery_reservation_conflict");
        }
        catch (Exception ex) when (ex is not OperationCanceledException && db.DataProvider.IsTransientException(ex))
        {
            Logger.LogWarning("Delivery scheduling operation unavailable: {ErrorType}", ex.GetType().Name);
            return Error(503, "delivery_scheduling_retry_required");
        }
    }

    private bool IsDeliveryConflict(Exception ex) =>
        ex is TimeoutException or DbUpdateConcurrencyException ||
        ex is DbUpdateException update && db.DataProvider.IsUniquenessViolationException(update);

    private async Task<bool> DeliveryShippingCurrentAsync(CheckoutDraft draft, ShoppingCart native, CancellationToken ct)
    {
        if (!native.IsShippingRequired || native.ContainsRecurringItem() || draft.Shipping == null ||
            draft.Shipping.Id <= 0 || !CheckoutSessionState.ShippingComplete(draft, native))
            return false;

        var options = await checkoutOptions.QuoteShippingAsync(native, draft.ShippingAddressId!.Value, ct);
        return options?.Count(x => x.Id == draft.Shipping.Id && x.Rate == draft.Shipping.Rate &&
            string.Equals(x.Provider, draft.Shipping.Provider, StringComparison.OrdinalIgnoreCase)) == 1;
    }

    [HttpGet("{id:guid}/payment-methods")]
    public async Task<ActionResult<IReadOnlyList<CheckoutPaymentOptionDto>>> PaymentMethods(Guid id, CancellationToken ct)
    {
        var loaded = await LoadCurrentAsync(id, null, ct);
        if (loaded.Error != null) return loaded.Error;
        if (!CheckoutSessionState.ShippingComplete(loaded.Draft!, loaded.Native!)) return Error(422, "checkout_shipping_required");
        if (!await deliveryScheduling.IsCompleteAsync(loaded.Draft!, ct)) return Error(422, "delivery_slot_required_or_expired");
        var available = await checkoutOptions.GetAvailablePaymentMethodsAsync(loaded.Native!);
        return Ok(available);
    }

    [HttpPut("{id:guid}/payment-method")]
    public async Task<ActionResult<CheckoutSessionDto>> SetPayment(Guid id, [FromBody] CheckoutPaymentSelectionRequest input, CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var loaded = await LoadCurrentAsync(id, input.Revision, ct);
        if (loaded.Error != null) return loaded.Error;
        var draft = loaded.Draft!;
        var native = loaded.Native!;
        if (!CheckoutSessionState.ShippingComplete(draft, native)) return Error(422, "checkout_shipping_required");
        if (!await deliveryScheduling.IsCompleteAsync(draft, ct)) return Error(422, "delivery_slot_required_or_expired");
        if (!native.Requirements.HasFlag(CheckoutRequirements.Payment)) return Error(422, "payment_not_required");
        if (native.IsShippingRequired)
        {
            var offered = await checkoutOptions.QuoteShippingAsync(native, draft.ShippingAddressId!.Value, ct);
            if (offered == null || !offered.Any(x => x.Id == draft.Shipping!.Id &&
                string.Equals(x.Provider, draft.Shipping.Provider, StringComparison.OrdinalIgnoreCase) &&
                x.Rate == draft.Shipping.Rate))
                return Error(409, "shipping_rate_changed");
        }
        var available = await checkoutOptions.GetAvailablePaymentMethodsAsync(native);
        var method = available.FirstOrDefault(x => string.Equals(x.SystemName, input.SystemName, StringComparison.OrdinalIgnoreCase));
        if (method == null) return Error(422, "payment_method_unavailable");
        var next = (draft with { Payment = method }).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(await ToDtoAsync(next, loaded.Cart!, native, ct));
    }

    // Explicitly copies a draft into native checkout data; separated from the fresh-request quote
    // because native calculation services cache address/payment dependent data within a request.
    [HttpPost("{id:guid}/review")]
    public async Task<ActionResult<CheckoutReviewPreparedDto>> PrepareReview(Guid id, [FromBody] PrepareCheckoutReviewRequest input, CancellationToken ct)
    {
        if (!reviewService.NativeCheckoutEnabled) return Error(409, "native_checkout_disabled");
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var draft = drafts.Read();
        if (draft == null || draft.Id != id) return Error(404, "checkout_session_not_found");
        if (draft.Revision != input.Revision || draft.ExpiresAt <= DateTime.UtcNow)
            return Error(409, "stale_checkout_revision");
        if (draft.PreparedCartFingerprint != null)
            return Error(409, "checkout_review_already_prepared");
        var loaded = await LoadCurrentAsync(id, input.Revision, ct);
        if (loaded.Error != null) return loaded.Error;
        var native = loaded.Native!;
        if (!CheckoutSessionState.ShippingComplete(draft, native) || draft.Payment == null)
            return Error(422, "checkout_selection_required");
        if (!await deliveryScheduling.IsCompleteAsync(draft, ct)) return Error(409, "delivery_slot_required_or_expired");
        if (!reviewService.CanPlaceWith(draft.Payment.SystemName)) return Error(409, "native_checkout_disabled");
        if (!await offlineEligibility.SupportsAsync(native, draft)) return Error(409, "checkout_requires_browser");
        var previous = await confirmationService.ReadAttemptAsync(ct);
        if (previous != null && previous.Status == "started" && !await confirmationService.OrderExistsAsync(previous.SessionId, ct))
            return Error(409, "checkout_attempt_requires_reconciliation");
        var prepared = await reviewService.PrepareNativeSelectionsAsync(draft, native, ct);
        if (prepared == null)
            return Error(409, "shipping_rate_changed");
        return Ok(prepared);
    }

    [HttpGet("{id:guid}/review")]
    public async Task<ActionResult<CheckoutReviewDto>> Review(Guid id, CancellationToken ct)
    {
        if (!reviewService.NativeCheckoutEnabled) return Error(409, "native_checkout_disabled");
        var attempt = await confirmationService.ReadAttemptAsync(ct);
        if (attempt?.SessionId == id) return Error(409, "checkout_attempt_exists");
        if (attempt != null && attempt.Status == "started" && !await confirmationService.OrderExistsAsync(attempt.SessionId, ct))
            return Error(409, "checkout_attempt_requires_reconciliation");
        var reviewed = await reviewService.GetReviewAsync(id, null, ct);
        if (reviewed.ErrorStatus != 0) return ReviewError(reviewed);
        return Ok(StorefrontCurrencyDisplay.Review(currencies, reviewed.Review!));
    }

    // The order GUID is the draft GUID. Durable reservation is written before invoking Native placement.
    // No automated retry after any ambiguous result, even if the client disconnects.
    [HttpPost("{id:guid}/confirm")]
    public async Task<ActionResult<CheckoutConfirmationDto>> Confirm(Guid id, [FromBody] ConfirmCheckoutRequest input,
        [FromHeader(Name = "Idempotency-Key")] string key, CancellationToken ct)
    {
        if (!reviewService.NativeCheckoutEnabled) return Error(409, "native_checkout_disabled");
        if (!OfflineCheckoutPolicy.IsValidKey(key)) return Error(400, "invalid_idempotency_key");
        if (!input.AcceptTerms || input.ExpectedOrderTotal is null || input.ExpectedOrderTotal < 0)
            return Error(422, "checkout_confirmation_required");
        var parsedKey = Guid.Parse(key);
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();

        var existing = await confirmationService.ReadAttemptAsync(ct);
        if (existing?.SessionId == id)
        {
            if (!existing.Matches(parsedKey, input)) return Error(409, "idempotency_conflict");
            return Ok(await confirmationService.GetConfirmationStateAsync(id, existing, ct));
        }
        if (await confirmationService.OwnedOrderExistsAsync(id, ct))
            return Error(409, "order_already_exists");
        if (existing != null && existing.Status == "started" && !await confirmationService.OrderExistsAsync(existing.SessionId, ct))
            return Error(409, "checkout_attempt_requires_reconciliation");

        var reviewed = await reviewService.GetReviewAsync(id, input.Revision, ct);
        if (reviewed.ErrorStatus != 0) return ReviewError(reviewed);
        var quote = reviewed.Review!;
        var acceptedPrimaryTotal = StorefrontCurrencyDisplay.AcceptedPrimaryTotal(currencies, quote, input);
        if (!acceptedPrimaryTotal.HasValue)
            return Error(409, "order_total_or_cart_changed");
        if (!await confirmationService.IsMinimumOrderPlacementIntervalValidAsync())
            return Error(409, "minimum_order_interval");

        var attempt = new CheckoutAttempt(id, parsedKey, input.Revision, input.ExpectedOrderTotal.Value,
            input.CurrencyCode, input.CartFingerprint, DateTime.UtcNow);
        var result = await confirmationService.TryPlaceAsync(attempt, reviewed.Draft!, quote, acceptedPrimaryTotal.Value, ct);
        if (result == null)
            return Error(409, "checkout_attempt_exists");
        return Ok(result);
    }

    [HttpGet("{id:guid}/confirmation")]
    public async Task<ActionResult<CheckoutConfirmationDto>> Confirmation(Guid id, CancellationToken ct)
    {
        var attempt = await confirmationService.ReadAttemptAsync(ct);
        if (attempt?.SessionId != id && !await confirmationService.OwnedOrderExistsAsync(id, ct)) return Error(404, "checkout_attempt_not_found");
        return Ok(await confirmationService.GetConfirmationStateAsync(id, attempt?.SessionId == id ? attempt : null, ct));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Abandon(Guid id, CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var draft = drafts.Read();
        if (draft?.Id != id) return Error(404, "checkout_session_not_found");
        // Does not remove a durable attempt or overwrite native selections.
        if (!await deliveryScheduling.ReleaseAsync(draft, ct)) return Error(409, "delivery_reservation_conflict");
        await drafts.ClearAsync(ct);
        return NoContent();
    }

    private ObjectResult ReviewError(CheckoutReviewResult result)
    {
        if (result.Warnings == null)
            return Error(result.ErrorStatus, result.ErrorCode!);

        var problem = new ProblemDetails { Status = result.ErrorStatus, Title = result.ErrorCode };
        problem.Extensions["warnings"] = result.Warnings;
        return UnprocessableEntity(problem);
    }

    private sealed record LoadResult(CheckoutDraft? Draft = null, CartStateDto? Cart = null,
        ShoppingCart? Native = null, ObjectResult? Error = null);

    private async Task<LoadResult> LoadCurrentAsync(Guid id, int? expectedRevision, CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null || draft.Id != id) return new(Error: Error(404, "checkout_session_not_found"));
        if (draft.ExpiresAt <= DateTime.UtcNow) return new(Error: Error(409, "checkout_session_expired"));
        if (draft.PreparedCartFingerprint != null) return new(Error: Error(409, "checkout_review_prepared_restart_to_edit"));
        if (expectedRevision.HasValue && expectedRevision != draft.Revision)
            return new(Error: Error(RevisionConflict, "stale_checkout_revision"));
        var state = await cartFacade.StateAsync(ct);
        if (!draft.IsCurrent(state.Revision, DateTime.UtcNow)) return new(Error: Error(409, "checkout_cart_changed"));
        if (!state.Checkout.CanStart) return new(Error: Error(422, "checkout_not_ready"));
        if (!await addressChecks.AreAddressesCurrentAsync(draft, ct)) return new(Error: Error(409, "checkout_address_changed"));
        return new(draft, state, await GetNativeCartAsync());
    }

    private async Task<CheckoutSessionDto> ToDtoAsync(CheckoutDraft draft, CartStateDto state, ShoppingCart native, CancellationToken ct)
    {
        var dto = await sessionState.ToDtoAsync(draft, state, native, ct,
            () => Url.RouteUrl("Checkout") ?? Url.Content("~/checkout") ?? "/checkout");
        return dto.ShippingMethod == null ? dto : dto with
        {
            ShippingMethod = StorefrontCurrencyDisplay.Shipping(currencies, dto.ShippingMethod)
        };
    }
}
