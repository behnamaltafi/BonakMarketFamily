#nullable enable
using Microsoft.Extensions.Logging;
using BonakMarket.Core.Checkout.Attributes;
using BonakMarket.Core.Stores;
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
using BonakMarket.Core.Localization;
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
    CartFacade cartFacade, IShoppingCartService carts, IShippingService shipping,
    CheckoutReviewService reviews, IOrderProcessingService processing, IStoreContext stores,
    ICurrencyService currencies, ILogger<CheckoutSessionsController> logger,
    CheckoutDraftStore drafts, CheckoutSessionState sessionState, CheckoutOptions checkoutOptions,
    CheckoutAddressChecks addressChecks, OfflineCheckoutEligibility offlineEligibility,
    CheckoutAttemptStore attempts, CheckoutDeliveryService deliveryScheduling, CheckoutAttributeOptions checkoutAttributes,
    ILocalizationService? localization = null) : StorefrontController
{
    private const int RevisionConflict = 409;
    private bool NativeCheckoutEnabled => db.DataProvider.ProviderType == DbSystemType.SqlServer;

    // Scheduling is a shipping capability. Native placement and provider
    // eligibility remain enforced by the existing checkout gates.
    private bool DeliverySchedulingSupported => deliveryScheduling.IsSupported;

    private Task<ShoppingCart> NativeCart() => carts.GetCartAsync(request.Customer, ShoppingCartType.ShoppingCart, request.StoreId);

    /// <summary>Creates or resumes the single current draft for this customer/store.</summary>
    [HttpPost]
    public async Task<ActionResult<CheckoutSessionDto>> Start(CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var pending = await attempts.ReadAsync(ct);
        if (await attempts.RequiresReconciliationAsync(pending, ct))
            return RecoveryRequired(pending.SessionId);
        var state = await cartFacade.StateAsync(ct);
        if (!state.Checkout.CanStart)
        {
            var problem = new ProblemDetails { Status = 422, Title = "checkout_not_ready" };
            problem.Extensions["blockers"] = state.Checkout.Blockers;
            problem.Extensions["warnings"] = state.Warnings;
            return UnprocessableEntity(problem);
        }

        var native = await NativeCart();
        var draft = drafts.Read();
        if (draft == null || draft.ExpiresAt <= DateTime.UtcNow || !await addressChecks.AddressesCurrent(draft, ct) ||
            (draft.PreparedCartFingerprint != null && !await deliveryScheduling.IsCompleteAsync(draft, ct)) ||
            (draft.PreparedCartFingerprint == null ? !draft.IsCurrent(state.Revision, DateTime.UtcNow) :
                draft.PreparedCartFingerprint != await sessionState.RawCartFingerprint(ct) || !sessionState.NativeSelectionsMatch(draft)))
        {
            if (draft != null && !await deliveryScheduling.ReleaseAsync(draft, ct))
                return Error(409, "delivery_reservation_conflict");
            draft = CheckoutDraft.Create(state.Revision, DateTime.UtcNow);
            await drafts.SaveAsync(draft, ct);
        }

        return Ok(await sessionState.ToResponseAsync(draft, state, native, ct, CheckoutUrl));
    }

    [HttpGet("current")]
    public async Task<ActionResult<CheckoutSessionDto>> Current(CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null) return Error(404, "checkout_session_not_found");
        return Ok(await sessionState.ToResponseAsync(draft, await cartFacade.StateAsync(ct), await NativeCart(), ct, CheckoutUrl));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CheckoutSessionDto>> Get(Guid id, CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null || draft.Id != id) return Error(404, "checkout_session_not_found");
        return Ok(await sessionState.ToResponseAsync(draft, await cartFacade.StateAsync(ct), await NativeCart(), ct, CheckoutUrl));
    }

    [HttpPut("{id:guid}/addresses")]
    public async Task<ActionResult<CheckoutSessionDto>> SetAddresses(Guid id, [FromBody] CheckoutAddressesRequest input, CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var loaded = await LoadCurrent(id, input.Revision, ct);
        if (loaded.Error != null) return loaded.Error;
        var draft = loaded.Draft!;
        var native = loaded.Native!;
        var needsBilling = native.Requirements.HasFlag(CheckoutRequirements.BillingAddress);
        if (needsBilling != input.BillingAddressId.HasValue || native.IsShippingRequired != input.ShippingAddressId.HasValue)
            return Error(422, "checkout_addresses_required");

        var billing = input.BillingAddressId.HasValue ? await addressChecks.OwnedAddress(input.BillingAddressId.Value, ct) : null;
        var delivery = input.ShippingAddressId.HasValue ? await addressChecks.OwnedAddress(input.ShippingAddressId.Value, ct) : null;
        if ((input.BillingAddressId.HasValue && billing == null) || (input.ShippingAddressId.HasValue && delivery == null))
            return Error(404, "address_not_found");
        if ((billing != null && !await addressChecks.ValidAddress(billing, false)) || (delivery != null && !await addressChecks.ValidAddress(delivery, true)))
            return Error(422, "invalid_checkout_address");

        var billingFingerprint = CheckoutAddressChecks.AddressFingerprint(billing);
        var shippingFingerprint = CheckoutAddressChecks.AddressFingerprint(delivery);
        if (draft.BillingAddressId == billing?.Id && draft.ShippingAddressId == delivery?.Id &&
            draft.BillingFingerprint == billingFingerprint && draft.ShippingFingerprint == shippingFingerprint)
            return Ok(await sessionState.ToResponseAsync(draft, loaded.Cart!, native, ct, CheckoutUrl));

        if (!await deliveryScheduling.ReleaseAsync(draft, ct)) return Error(409, "delivery_reservation_conflict");
        var next = draft.WithAddresses(billing?.Id, delivery?.Id, billingFingerprint, shippingFingerprint).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(await sessionState.ToResponseAsync(next, loaded.Cart!, native, ct, CheckoutUrl));
    }

    [HttpGet("{id:guid}/shipping-options")]
    public async Task<ActionResult<IReadOnlyList<CheckoutShippingOptionDto>>> ShippingOptions(Guid id, CancellationToken ct)
    {
        var loaded = await LoadCurrent(id, null, ct);
        if (loaded.Error != null) return loaded.Error;
        var draft = loaded.Draft!;
        var native = loaded.Native!;
        if (!native.IsShippingRequired) return Ok(Array.Empty<CheckoutShippingOptionDto>());
        if (!CheckoutSessionState.AddressesComplete(draft, native)) return Error(422, "checkout_addresses_required");
        var options = await checkoutOptions.QuoteShipping(native, draft.ShippingAddressId!.Value, ct);
        if (options == null) return Error(422, "shipping_unavailable");
        return Ok(options.Select(x => StorefrontCurrencyDisplay.Shipping(currencies, x)).ToList());
    }

    [HttpPut("{id:guid}/shipping-method")]
    public async Task<ActionResult<CheckoutSessionDto>> SetShipping(Guid id, [FromBody] CheckoutShippingSelectionRequest input, CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var loaded = await LoadCurrent(id, input.Revision, ct);
        if (loaded.Error != null) return loaded.Error;
        var draft = loaded.Draft!;
        var native = loaded.Native!;
        if (!native.IsShippingRequired) return Error(422, "shipping_not_required");
        if (!CheckoutSessionState.AddressesComplete(draft, native)) return Error(422, "checkout_addresses_required");
        var options = await checkoutOptions.QuoteShipping(native, draft.ShippingAddressId!.Value, ct);
        var matches = options?.Where(x => x.Id == input.ShippingMethodId &&
            string.Equals(x.Provider, input.Provider, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches?.Count != 1) return Error(422, "shipping_option_unavailable");
        var option = matches[0];
        if (!StorefrontCurrencyDisplay.MatchesShipping(currencies, option, input))
            return Error(409, "shipping_rate_changed");

        if (draft.Shipping != null && CheckoutOptions.MatchesSelectedShipping(draft.Shipping, option.Id, option.Provider, option.Rate))
            return Ok(await sessionState.ToResponseAsync(draft, loaded.Cart!, native, ct, CheckoutUrl));

        if (!await deliveryScheduling.ReleaseAsync(draft, ct)) return Error(409, "delivery_reservation_conflict");
        var next = draft.WithShipping(option).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(await sessionState.ToResponseAsync(next, loaded.Cart!, native, ct, CheckoutUrl));
    }

    /// <summary>Lists delivery windows for the currently selected native shipping method.</summary>
    [HttpGet("{id:guid}/delivery-slots")]
    public Task<ActionResult<CheckoutDeliverySlotsDto>> DeliverySlots(Guid id, CancellationToken ct)
        => WithDeliveryErrorsAsync<CheckoutDeliverySlotsDto>(async () =>
        {
            if (!DeliverySchedulingSupported) return Error(409, "delivery_scheduling_unavailable");
            var loaded = await LoadCurrent(id, null, ct);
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
            var loaded = await LoadCurrent(id, input.Revision, ct);
            if (loaded.Error != null) return loaded.Error;
            var draft = loaded.Draft!;

            if (!await DeliveryShippingCurrentAsync(draft, loaded.Native!, ct))
                return Error(409, "shipping_option_unavailable");

            var reservation = await deliveryScheduling.TrySelectAsync(draft, input.DeliverySlotId, ct);
            if (reservation == null) return Error(409, "delivery_slot_unavailable");

            if (draft.DeliverySlotId == reservation.DeliverySlotId && draft.DeliveryReservationId == reservation.Id &&
                draft.DeliveryReservationVersion == reservation.Version)
                return Ok(await sessionState.ToResponseAsync(draft, loaded.Cart!, loaded.Native!, ct, CheckoutUrl));

            var next = draft.WithDelivery(reservation.DeliverySlotId, reservation.Id, reservation.Version).Advance();
            await drafts.SaveAsync(next, ct);
            return Ok(await sessionState.ToResponseAsync(next, loaded.Cart!, loaded.Native!, ct, CheckoutUrl));
        });

    /// <summary>Releases only the current provisional allocation and invalidates payment selection.</summary>
    [HttpDelete("{id:guid}/delivery-slot")]
    public Task<ActionResult<CheckoutSessionDto>> ClearDeliverySlot(Guid id, [FromQuery, Microsoft.AspNetCore.Mvc.ModelBinding.BindRequired, System.ComponentModel.DataAnnotations.Range(1, int.MaxValue)] int revision, CancellationToken ct)
        => WithDeliveryErrorsAsync<CheckoutSessionDto>(async () =>
        {
            await using var handle = await drafts.AcquireAsync(ct);
            await request.Customer.GenericAttributes.ReloadAsync();
            var loaded = await LoadCurrent(id, revision, ct);
            if (loaded.Error != null) return loaded.Error;
            var draft = loaded.Draft!;
            if (!await deliveryScheduling.ReleaseAsync(draft, ct))
                return Error(409, "delivery_reservation_conflict");

            var next = draft.WithDelivery(null, null, null).Advance();
            await drafts.SaveAsync(next, ct);
            return Ok(await sessionState.ToResponseAsync(next, loaded.Cart!, loaded.Native!, ct, CheckoutUrl));
        });

    private async Task<ActionResult<T>> WithDeliveryErrorsAsync<T>(Func<Task<ActionResult<T>>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception ex) when (IsDeliveryConflict(ex))
        {
            logger.LogWarning("Delivery scheduling operation conflicted: {ErrorType}", ex.GetType().Name);
            return Error(409, "delivery_reservation_conflict");
        }
        catch (Exception ex) when (ex is not OperationCanceledException && db.DataProvider.IsTransientException(ex))
        {
            logger.LogWarning("Delivery scheduling operation unavailable: {ErrorType}", ex.GetType().Name);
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

        var options = await checkoutOptions.QuoteShipping(native, draft.ShippingAddressId!.Value, ct);
        return options?.Count(x => CheckoutOptions.MatchesSelectedShipping(draft.Shipping, x.Id, x.Provider, x.Rate)) == 1;
    }

    /// <summary>Reads supported native checkout options, including an admin-configured paper invoice choice.</summary>
    [HttpGet("{id:guid}/attributes")]
    public async Task<ActionResult<CheckoutAttributesDto>> Attributes(Guid id, CancellationToken ct)
    {
        var loaded = await LoadCurrent(id, null, ct);
        if (loaded.Error != null) return loaded.Error;
        var options = await checkoutAttributes.ReadAsync(loaded.Native!, loaded.Draft!);
        return options == null ? AttributeError(409, "checkout_attributes_unsupported") : Ok(options);
    }

    /// <summary>Replaces provisional selections using current native IDs and both revisions.</summary>
    [HttpPut("{id:guid}/attributes")]
    public async Task<ActionResult<CheckoutAttributesDto>> SetAttributes(Guid id, [FromBody] CheckoutAttributesRequest input, CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var loaded = await LoadCurrent(id, input.Revision, ct);
        if (loaded.Error != null) return loaded.Error;
        var draft = loaded.Draft!;
        var attempt = await attempts.ReadAsync(ct);
        if (attempt?.SessionId == id || await attempts.OrderExistsAsync(id, ct))
            return RecoveryRequired(id);
        if (await attempts.RequiresReconciliationAsync(attempt, ct))
            return RecoveryRequired(attempt!.SessionId);

        var options = await checkoutAttributes.ReadAsync(loaded.Native!, draft);
        if (options == null) return AttributeError(409, "checkout_attributes_unsupported");
        if (options.ConfigurationRevision != input.ConfigurationRevision)
            return AttributeError(409, "checkout_attributes_changed");
        if (!CheckoutAttributeOptions.ValidChoices(options.Attributes, input.Choices))
            return AttributeError(422, "checkout_attributes_invalid");

        if (draft.AttributeConfigurationRevision == input.ConfigurationRevision &&
            CheckoutAttributeOptions.SameChoices(draft.AttributeChoices, input.Choices))
            return Ok(options);

        // Invalidate downstream choices and release any provisional delivery hold.
        if (!await deliveryScheduling.ReleaseAsync(draft, ct)) return Error(409, "delivery_reservation_conflict");
        var next = draft.WithAddresses(draft.BillingAddressId, draft.ShippingAddressId,
            draft.BillingFingerprint, draft.ShippingFingerprint) with
        {
            AttributeChoices = input.Choices.OrderBy(x => x.AttributeId).ThenBy(x => x.ValueId).ToArray(),
            AttributeConfigurationRevision = input.ConfigurationRevision
        };
        next = next.Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(CheckoutAttributeOptions.ProjectSelections(options, next));
    }

    private ObjectResult AttributeError(int status, string code)
    {
        var problem = new ProblemDetails { Status = status, Title = localization?.GetResource("Plugins.StorefrontApi.Errors." + code) ?? code };
        problem.Extensions["code"] = code;
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    [HttpGet("{id:guid}/payment-methods")]
    public async Task<ActionResult<IReadOnlyList<CheckoutPaymentOptionDto>>> PaymentMethods(Guid id, CancellationToken ct)
    {
        var loaded = await LoadCurrent(id, null, ct);
        if (loaded.Error != null) return loaded.Error;
        if (!CheckoutSessionState.ShippingComplete(loaded.Draft!, loaded.Native!)) return Error(422, "checkout_shipping_required");
        if (!await deliveryScheduling.IsCompleteAsync(loaded.Draft!, ct)) return Error(422, "delivery_slot_required_or_expired");
        var available = await checkoutOptions.AvailablePaymentMethods(loaded.Native!);
        return Ok(available);
    }

    [HttpPut("{id:guid}/payment-method")]
    public async Task<ActionResult<CheckoutSessionDto>> SetPayment(Guid id, [FromBody] CheckoutPaymentSelectionRequest input, CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var loaded = await LoadCurrent(id, input.Revision, ct);
        if (loaded.Error != null) return loaded.Error;
        var draft = loaded.Draft!;
        var native = loaded.Native!;
        if (!CheckoutSessionState.ShippingComplete(draft, native)) return Error(422, "checkout_shipping_required");
        if (!await deliveryScheduling.IsCompleteAsync(draft, ct)) return Error(422, "delivery_slot_required_or_expired");
        if (!native.Requirements.HasFlag(CheckoutRequirements.Payment)) return Error(422, "payment_not_required");
        if (native.IsShippingRequired)
        {
            var offered = await checkoutOptions.QuoteShipping(native, draft.ShippingAddressId!.Value, ct);
            if (offered == null || !offered.Any(x => CheckoutOptions.MatchesSelectedShipping(draft.Shipping!, x.Id, x.Provider, x.Rate)))
                return Error(409, "shipping_rate_changed");
        }
        var available = await checkoutOptions.AvailablePaymentMethods(native);
        var method = available.FirstOrDefault(x => string.Equals(x.SystemName, input.SystemName, StringComparison.OrdinalIgnoreCase));
        if (method == null) return Error(422, "payment_method_unavailable");
        if (draft.Payment == method) return Ok(await sessionState.ToResponseAsync(draft, loaded.Cart!, native, ct, CheckoutUrl));
        var next = (draft with { Payment = method }).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(await sessionState.ToResponseAsync(next, loaded.Cart!, native, ct, CheckoutUrl));
    }

    // Explicitly copies a draft into native checkout data; separated from the fresh-request quote
    // because native calculation services cache address/payment dependent data within a request.
    [HttpPost("{id:guid}/review")]
    public async Task<ActionResult<CheckoutReviewPreparedDto>> PrepareReview(Guid id, [FromBody] PrepareCheckoutReviewRequest input, CancellationToken ct)
    {
        if (!NativeCheckoutEnabled) return Error(409, "native_checkout_disabled");
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var draft = drafts.Read();
        if (draft == null || draft.Id != id) return Error(404, "checkout_session_not_found");
        if (draft.Revision != input.Revision || draft.ExpiresAt <= DateTime.UtcNow)
            return Error(409, "stale_checkout_revision");
        if (draft.PreparedCartFingerprint != null)
            return Error(409, "checkout_review_already_prepared");
        var loaded = await LoadCurrent(id, input.Revision, ct);
        if (loaded.Error != null) return loaded.Error;
        var native = loaded.Native!;
        if (!CheckoutSessionState.ShippingComplete(draft, native) || draft.Payment == null)
            return Error(422, "checkout_selection_required");
        if (!await deliveryScheduling.IsCompleteAsync(draft, ct)) return Error(409, "delivery_slot_required_or_expired");
        if (!await offlineEligibility.SupportsAsync(native, draft)) return Error(409, "checkout_requires_browser");
        var previous = await attempts.ReadAsync(ct);
        if (await attempts.RequiresReconciliationAsync(previous, ct))
            return Error(409, "checkout_attempt_requires_reconciliation");
        var billing = draft.BillingAddressId.HasValue ? await addressChecks.OwnedAddress(draft.BillingAddressId.Value, ct) : null;
        var delivery = draft.ShippingAddressId.HasValue ? await addressChecks.OwnedAddress(draft.ShippingAddressId.Value, ct) : null;
        ShippingOption? selected = null;
        if (native.IsShippingRequired)
        {
            var response = await shipping.GetShippingOptionsAsync(native, delivery, storeId: request.StoreId);
            var matches = response.ShippingOptions.Where(x => CheckoutOptions.MatchesSelectedShipping(
                draft.Shipping!, x.ShippingMethodId, x.ShippingRateComputationMethodSystemName, x.Rate)).ToList();
            if (matches.Count != 1) return Error(409, "shipping_rate_changed");
            selected = matches[0];
        }
        CheckoutAttributeSelection? attributeSelection = null;
        if (draft.AttributeChoices != null)
        {
            attributeSelection = await checkoutAttributes.CreateSelectionAsync(native, draft);
            if (attributeSelection == null) return AttributeError(409, "checkout_attributes_changed");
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
        if (attributeSelection != null)
            ga.CheckoutAttributes = attributeSelection;
        var next = (draft with { PreparedCartFingerprint = await sessionState.RawCartFingerprint(ct) }).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(new CheckoutReviewPreparedDto(next.Id, next.Revision));
    }

    [HttpGet("{id:guid}/review")]
    public async Task<ActionResult<CheckoutReviewDto>> Review(Guid id, CancellationToken ct)
    {
        if (!NativeCheckoutEnabled) return Error(409, "native_checkout_disabled");
        var attempt = await attempts.ReadAsync(ct);
        if (attempt?.SessionId == id) return Error(409, "checkout_attempt_exists");
        if (await attempts.RequiresReconciliationAsync(attempt, ct))
            return Error(409, "checkout_attempt_requires_reconciliation");
        var reviewed = await reviews.GetAsync(id, null, ct);
        if (reviewed.ErrorStatus is int status) return ReviewError(reviewed, status);
        return Ok(StorefrontCurrencyDisplay.Review(currencies, reviewed.Review!));
    }

    // The order GUID is the draft GUID. Durable reservation is written before invoking Native placement.
    // No automated retry after any ambiguous result, even if the client disconnects.
    [HttpPost("{id:guid}/confirm")]
    public async Task<ActionResult<CheckoutConfirmationDto>> Confirm(Guid id, [FromBody] ConfirmCheckoutRequest input,
        [FromHeader(Name = "Idempotency-Key")] string key, CancellationToken ct)
    {
        if (!NativeCheckoutEnabled) return Error(409, "native_checkout_disabled");
        if (!OfflineCheckoutPolicy.IsValidKey(key)) return Error(400, "invalid_idempotency_key");
        if (!input.AcceptTerms || input.ExpectedOrderTotal is null || input.ExpectedOrderTotal < 0)
            return Error(422, "checkout_confirmation_required");
        var parsedKey = Guid.Parse(key);
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();

        var existing = await attempts.ReadAsync(ct);
        if (existing?.SessionId == id)
        {
            if (!existing.Matches(parsedKey, input)) return Error(409, "idempotency_conflict");
            return Ok(await ConfirmationState(id, existing, ct));
        }
        if (await StorefrontScope.Orders(db, request.Customer, request.StoreId).AnyAsync(x => x.OrderGuid == id, ct))
            return Error(409, "order_already_exists");
        if (await attempts.RequiresReconciliationAsync(existing, ct))
            return Error(409, "checkout_attempt_requires_reconciliation");

        var reviewed = await reviews.GetAsync(id, input.Revision, ct);
        if (reviewed.ErrorStatus is int status) return ReviewError(reviewed, status);
        var quote = reviewed.Review!;
        var acceptedPrimaryTotal = StorefrontCurrencyDisplay.AcceptedPrimaryTotal(currencies, quote, input);
        if (!acceptedPrimaryTotal.HasValue)
            return Error(409, "order_total_or_cart_changed");
        if (!await processing.IsMinimumOrderPlacementIntervalValidAsync(request.Customer, stores.CurrentStore))
            return Error(409, "minimum_order_interval");

        var attempt = new CheckoutAttempt(id, parsedKey, input.Revision, input.ExpectedOrderTotal.Value,
            input.CurrencyCode, input.CartFingerprint, DateTime.UtcNow);
        if (!await attempts.TryReserveAsync(attempt, reviewed.Draft!, quote, ct))
            return Error(409, "checkout_attempt_exists");

        // From here the server must finish or preserve the durable uncertain state. Client cancellation is not a retry signal.
        var payment = new ProcessPaymentRequest { CustomerId = request.Customer.Id, StoreId = request.StoreId,
            OrderGuid = id, PaymentMethodSystemName = reviewed.Draft!.Payment!.SystemName,
            ExpectedOrderTotal = acceptedPrimaryTotal.Value, ExpectedOrderCurrencyCode = quote.CurrencyCode,
            DeliveryReservationId = reviewed.Draft.DeliveryReservationId,
            DeliveryReservationVersion = reviewed.Draft.DeliveryReservationVersion };
        try
        {
            var result = await processing.PlaceOrderAsync(payment, CancellationToken.None);
            if (!result.Success && result.PlacedOrder == null && !await attempts.OrderExistsAsync(id, CancellationToken.None))
            {
                var rejected = attempt with { Status = "rejected" };
                await attempts.MarkRejectedAsync(attempt, rejected, CancellationToken.None);
                await deliveryScheduling.ReleaseAsync(reviewed.Draft!, CancellationToken.None);
                return Ok(await ConfirmationState(id, rejected, CancellationToken.None));
            }
        }
        catch (Exception)
        {
            // Preserve the reservation. A failure after native commit can still have produced an order.
            // Never automatically invoke PlaceOrder again. No payment/request data in the log.
            logger.LogWarning("Native checkout attempt {SessionId} requires outcome reconciliation.", id);
        }
        return Ok(await ConfirmationState(id, attempt, CancellationToken.None));
    }

    [HttpGet("{id:guid}/confirmation")]
    public async Task<ActionResult<CheckoutConfirmationDto>> Confirmation(Guid id, CancellationToken ct)
    {
        var attempt = await attempts.ReadAsync(ct);
        if (attempt?.SessionId != id && !await StorefrontScope.Orders(db, request.Customer, request.StoreId)
            .AnyAsync(x => x.OrderGuid == id, ct)) return Error(404, "checkout_attempt_not_found");
        return Ok(await ConfirmationState(id, attempt?.SessionId == id ? attempt : null, ct));
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Abandon(Guid id, [FromQuery, Microsoft.AspNetCore.Mvc.ModelBinding.BindRequired, System.ComponentModel.DataAnnotations.Range(1, int.MaxValue)] int revision, CancellationToken ct)
    {
        await using var handle = await drafts.AcquireAsync(ct);
        await request.Customer.GenericAttributes.ReloadAsync();
        var draft = drafts.Read();
        if (draft?.Id != id) return Error(404, "checkout_session_not_found");
        if (draft.Revision != revision) return Error(409, "stale_checkout_revision");
        var attempt = await attempts.ReadAsync(ct);
        if (attempt?.SessionId == id && await attempts.RequiresReconciliationAsync(attempt, ct))
            return RecoveryRequired(id);
        // Does not remove a durable attempt or overwrite native selections.
        if (!await deliveryScheduling.ReleaseAsync(draft, ct)) return Error(409, "delivery_reservation_conflict");
        await drafts.ClearAsync(ct);
        return NoContent();
    }

    private ObjectResult RecoveryRequired(Guid sessionId)
    {
        var problem = new ProblemDetails { Status = 409, Title = "checkout_attempt_requires_reconciliation" };
        problem.Extensions["sessionId"] = sessionId;
        return new ObjectResult(problem) { StatusCode = 409, ContentTypes = { "application/problem+json" } };
    }

    private async Task<CheckoutConfirmationDto> ConfirmationState(Guid id, CheckoutAttempt? attempt, CancellationToken ct)
    {
        var order = await StorefrontScope.Orders(db, request.Customer, request.StoreId).AsNoTracking()
            .FirstOrDefaultAsync(x => x.OrderGuid == id, ct);
        if (order != null) return new(id, "placed", order.Id, order.OrderNumber, OrderStatusMapping.Payment(order.PaymentStatusId, localization), false);
        var rejected = attempt?.Status == "rejected";
        return new(id, rejected ? "rejected" : "requiresReconciliation", null, null, null, !rejected);
    }

    private ObjectResult ReviewError(CheckoutReviewResult reviewed, int status)
    {
        if (reviewed.Warnings == null)
            return Error(status, reviewed.ErrorCode!);

        var problem = new ProblemDetails { Status = status, Title = reviewed.ErrorCode };
        problem.Extensions["warnings"] = reviewed.Warnings;
        return UnprocessableEntity(problem);
    }

    private sealed record LoadResult(CheckoutDraft? Draft = null, CartStateDto? Cart = null,
        ShoppingCart? Native = null, ObjectResult? Error = null);

    private async Task<LoadResult> LoadCurrent(Guid id, int? expectedRevision, CancellationToken ct)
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
        if (!await addressChecks.AddressesCurrent(draft, ct)) return new(Error: Error(409, "checkout_address_changed"));
        return new(draft, state, await NativeCart());
    }

    private string CheckoutUrl() => Url.RouteUrl("Checkout") ?? Url.Content("~/checkout") ?? "/checkout";
}
