#nullable enable
using System.Text.Json;
using System.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using BonakMarket.Core.Checkout.Attributes;
using BonakMarket.Core.Checkout.Cart.Events;
using BonakMarket.Core.Stores;
using BonakMarket.Events;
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
    CartFacade cartFacade, IShoppingCartService carts, IShippingService shipping, IConfiguration configuration,
    IOrderCalculationService calculations, IOrderProcessingService processing, IStoreContext stores,
    ICurrencyService currencies, IEventPublisher events, ILogger<CheckoutSessionsController> logger,
    CheckoutDraftStore drafts, CheckoutSessionState sessionState, CheckoutOptions checkoutOptions,
    CheckoutAddressChecks addressChecks, OfflineCheckoutEligibility offlineEligibility,
    CheckoutPlacementEvidenceStore placementEvidence, CheckoutDeliveryService deliveryScheduling, ILocalizationService? localization = null) : StorefrontController
{
    private const int RevisionConflict = 409;
    private const string AttemptKey = "BonakMarket.Storefront.OrderAttempt.v1";
    private bool OfflineEnabled => configuration.GetValue<bool>("StorefrontApi:EnableOfflineCheckout") && db.DataProvider.ProviderType == DbSystemType.SqlServer;
    private bool NativeCheckoutEnabled => OfflineEnabled ||
        (db.DataProvider.ProviderType == DbSystemType.SqlServer && OnlineCheckoutPolicy.AnyReleased &&
            configuration.GetValue<bool>("StorefrontApi:EnableOnlineCheckout"));

    private bool CanPlaceWith(string? systemName) => OnlineCheckoutPolicy.IsSupported(systemName)
        ? db.DataProvider.ProviderType == DbSystemType.SqlServer && OnlineCheckoutPolicy.IsEnabled(configuration, systemName)
        : OfflineEnabled;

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
        var pending = await ReadAttempt(ct);
        if (pending?.Status == "started" && !await OrderExists(pending.SessionId, ct))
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

        return Ok(await ToDto(draft, state, native, ct));
    }

    [HttpGet("current")]
    public async Task<ActionResult<CheckoutSessionDto>> Current(CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null) return Error(404, "checkout_session_not_found");
        return Ok(await ToDto(draft, await cartFacade.StateAsync(ct), await NativeCart(), ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CheckoutSessionDto>> Get(Guid id, CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null || draft.Id != id) return Error(404, "checkout_session_not_found");
        return Ok(await ToDto(draft, await cartFacade.StateAsync(ct), await NativeCart(), ct));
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
            return Ok(await ToDto(draft, loaded.Cart!, native, ct));

        if (!await deliveryScheduling.ReleaseAsync(draft, ct)) return Error(409, "delivery_reservation_conflict");
        var next = draft.WithAddresses(billing?.Id, delivery?.Id, billingFingerprint, shippingFingerprint).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(await ToDto(next, loaded.Cart!, native, ct));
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

        if (draft.Shipping != null && draft.Shipping.Id == option.Id && draft.Shipping.Rate == option.Rate &&
            string.Equals(draft.Shipping.Provider, option.Provider, StringComparison.OrdinalIgnoreCase))
            return Ok(await ToDto(draft, loaded.Cart!, native, ct));

        if (!await deliveryScheduling.ReleaseAsync(draft, ct)) return Error(409, "delivery_reservation_conflict");
        var next = draft.WithShipping(option).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(await ToDto(next, loaded.Cart!, native, ct));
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
                return Ok(await ToDto(draft, loaded.Cart!, loaded.Native!, ct));

            var next = draft.WithDelivery(reservation.DeliverySlotId, reservation.Id, reservation.Version).Advance();
            await drafts.SaveAsync(next, ct);
            return Ok(await ToDto(next, loaded.Cart!, loaded.Native!, ct));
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
            return Ok(await ToDto(next, loaded.Cart!, loaded.Native!, ct));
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
        return options?.Count(x => x.Id == draft.Shipping.Id && x.Rate == draft.Shipping.Rate &&
            string.Equals(x.Provider, draft.Shipping.Provider, StringComparison.OrdinalIgnoreCase)) == 1;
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
            if (offered == null || !offered.Any(x => x.Id == draft.Shipping!.Id &&
                string.Equals(x.Provider, draft.Shipping.Provider, StringComparison.OrdinalIgnoreCase) &&
                x.Rate == draft.Shipping.Rate))
                return Error(409, "shipping_rate_changed");
        }
        var available = await checkoutOptions.AvailablePaymentMethods(native);
        var method = available.FirstOrDefault(x => string.Equals(x.SystemName, input.SystemName, StringComparison.OrdinalIgnoreCase));
        if (method == null) return Error(422, "payment_method_unavailable");
        if (draft.Payment == method) return Ok(await ToDto(draft, loaded.Cart!, native, ct));
        var next = (draft with { Payment = method }).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(await ToDto(next, loaded.Cart!, native, ct));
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
        if (!CanPlaceWith(draft.Payment.SystemName)) return Error(409, "native_checkout_disabled");
        if (!await offlineEligibility.SupportsAsync(native, draft)) return Error(409, "checkout_requires_browser");
        var previous = await ReadAttempt(ct);
        if (previous != null && previous.Status == "started" && !await OrderExists(previous.SessionId, ct))
            return Error(409, "checkout_attempt_requires_reconciliation");
        var billing = draft.BillingAddressId.HasValue ? await addressChecks.OwnedAddress(draft.BillingAddressId.Value, ct) : null;
        var delivery = draft.ShippingAddressId.HasValue ? await addressChecks.OwnedAddress(draft.ShippingAddressId.Value, ct) : null;
        ShippingOption? selected = null;
        if (native.IsShippingRequired)
        {
            var response = await shipping.GetShippingOptionsAsync(native, delivery, storeId: request.StoreId);
            var matches = response.ShippingOptions.Where(x => x.ShippingMethodId == draft.Shipping!.Id &&
                string.Equals(x.ShippingRateComputationMethodSystemName, draft.Shipping.Provider, StringComparison.OrdinalIgnoreCase) &&
                x.Rate == draft.Shipping.Rate).ToList();
            if (matches.Count != 1) return Error(409, "shipping_rate_changed");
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
        var next = (draft with { PreparedCartFingerprint = await sessionState.RawCartFingerprint(ct) }).Advance();
        await drafts.SaveAsync(next, ct);
        return Ok(new CheckoutReviewPreparedDto(next.Id, next.Revision));
    }

    [HttpGet("{id:guid}/review")]
    public async Task<ActionResult<CheckoutReviewDto>> Review(Guid id, CancellationToken ct)
    {
        if (!NativeCheckoutEnabled) return Error(409, "native_checkout_disabled");
        var attempt = await ReadAttempt(ct);
        if (attempt?.SessionId == id) return Error(409, "checkout_attempt_exists");
        if (attempt != null && attempt.Status == "started" && !await OrderExists(attempt.SessionId, ct))
            return Error(409, "checkout_attempt_requires_reconciliation");
        var reviewed = await GetReview(id, null, ct);
        if (reviewed.Error != null) return reviewed.Error;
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

        var existing = await ReadAttempt(ct);
        if (existing?.SessionId == id)
        {
            if (!existing.Matches(parsedKey, input)) return Error(409, "idempotency_conflict");
            return Ok(await ConfirmationState(id, existing, ct));
        }
        if (await StorefrontScope.Orders(db, request.Customer, request.StoreId).AnyAsync(x => x.OrderGuid == id, ct))
            return Error(409, "order_already_exists");
        if (existing != null && existing.Status == "started" && !await OrderExists(existing.SessionId, ct))
            return Error(409, "checkout_attempt_requires_reconciliation");

        var reviewed = await GetReview(id, input.Revision, ct);
        if (reviewed.Error != null) return reviewed.Error;
        var quote = reviewed.Review!;
        var acceptedPrimaryTotal = StorefrontCurrencyDisplay.AcceptedPrimaryTotal(currencies, quote, input);
        if (!acceptedPrimaryTotal.HasValue)
            return Error(409, "order_total_or_cart_changed");
        if (!await processing.IsMinimumOrderPlacementIntervalValidAsync(request.Customer, stores.CurrentStore))
            return Error(409, "minimum_order_interval");

        var attempt = new CheckoutAttempt(id, parsedKey, input.Revision, input.ExpectedOrderTotal.Value,
            input.CurrencyCode, input.CartFingerprint, DateTime.UtcNow);
        // Serializable reservation also protects across processes when the installed distributed lock is local.
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            var row = await AttemptRows().SingleOrDefaultAsync(ct);
            var latest = row == null ? null : JsonSerializer.Deserialize<CheckoutAttempt>(row.Value);
            if (latest != null && (latest.SessionId == id ||
                latest.Status == "started" && !await OrderExists(latest.SessionId, ct)))
                return Error(409, "checkout_attempt_exists");
            if (row == null)
            {
                row = new GenericAttribute { EntityId = request.Customer.Id, KeyGroup = request.Customer.GenericAttributes.EntityName,
                    StoreId = request.StoreId, Key = AttemptKey, Value = JsonSerializer.Serialize(attempt) };
                db.GenericAttributes.Add(row);
            }
            else row.Value = JsonSerializer.Serialize(attempt);
            // Preserve the accepted native quote under its own order GUID. The latest
            // attempt may be replaced by a later checkout; its evidence must not be.
            await placementEvidence.StageAsync(new CheckoutPlacementEvidence(id, request.Customer.Id,
                request.StoreId, reviewed.Draft!.Payment!.SystemName, quote.PayableTotal,
                quote.CurrencyCode, DateTime.UtcNow), ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        // From here the server must finish or preserve the durable uncertain state. Client cancellation is not a retry signal.
        var payment = new ProcessPaymentRequest { CustomerId = request.Customer.Id, StoreId = request.StoreId,
            OrderGuid = id, PaymentMethodSystemName = reviewed.Draft!.Payment!.SystemName,
            ExpectedOrderTotal = acceptedPrimaryTotal.Value, ExpectedOrderCurrencyCode = quote.CurrencyCode,
            DeliveryReservationId = reviewed.Draft.DeliveryReservationId,
            DeliveryReservationVersion = reviewed.Draft.DeliveryReservationVersion };
        try
        {
            var result = await processing.PlaceOrderAsync(payment, CancellationToken.None);
            if (!result.Success && result.PlacedOrder == null && !await OrderExists(id, CancellationToken.None))
            {
                var rejected = attempt with { Status = "rejected" };
                // Update only the attempt row, never flush tracked entities from a rolled-back placement.
                await AttemptRows().Where(x => x.Value == JsonSerializer.Serialize(attempt))
                    .ExecuteUpdateAsync(x => x.SetProperty(y => y.Value, JsonSerializer.Serialize(rejected)), CancellationToken.None);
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
        var attempt = await ReadAttempt(ct);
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
        var attempt = await ReadAttempt(ct);
        if (attempt?.SessionId == id && attempt.Status == "started" && !await OrderExists(id, ct))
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

    private IQueryable<GenericAttribute> AttemptRows() => db.GenericAttributes.Where(x =>
        x.EntityId == request.Customer.Id && x.KeyGroup == request.Customer.GenericAttributes.EntityName &&
        x.StoreId == request.StoreId && x.Key == AttemptKey);

    private async Task<CheckoutAttempt?> ReadAttempt(CancellationToken ct)
    {
        var value = await AttemptRows().AsNoTracking().Select(x => x.Value).SingleOrDefaultAsync(ct);
        return value == null ? null : JsonSerializer.Deserialize<CheckoutAttempt>(value)
            ?? throw new InvalidOperationException("Invalid checkout attempt.");
    }

    private Task<bool> OrderExists(Guid id, CancellationToken ct) => db.Orders.IgnoreQueryFilters().AsNoTracking()
        .AnyAsync(x => x.OrderGuid == id, ct);

    private async Task<CheckoutConfirmationDto> ConfirmationState(Guid id, CheckoutAttempt? attempt, CancellationToken ct)
    {
        var order = await StorefrontScope.Orders(db, request.Customer, request.StoreId).AsNoTracking()
            .FirstOrDefaultAsync(x => x.OrderGuid == id, ct);
        if (order != null) return new(id, "placed", order.Id, order.OrderNumber, OrderStatusMapping.Payment(order.PaymentStatusId, localization), false);
        var rejected = attempt?.Status == "rejected";
        return new(id, rejected ? "rejected" : "requiresReconciliation", null, null, null, !rejected);
    }

    private sealed record ReviewResult(CheckoutDraft? Draft = null, CheckoutReviewDto? Review = null, ObjectResult? Error = null);

    private async Task<ReviewResult> GetReview(Guid id, int? revision, CancellationToken ct)
    {
        var draft = drafts.Read();
        if (draft == null || draft.Id != id) return new(Error: Error(404, "checkout_session_not_found"));
        if (draft.ExpiresAt <= DateTime.UtcNow || revision.HasValue && revision != draft.Revision)
            return new(Error: Error(409, "stale_checkout_revision"));
        if (draft.PreparedCartFingerprint == null || !sessionState.NativeSelectionsMatch(draft) ||
            draft.PreparedCartFingerprint != await sessionState.RawCartFingerprint(ct) || !await addressChecks.AddressesCurrent(draft, ct))
            return new(Error: Error(409, "checkout_review_stale"));
        var native = await NativeCart();
        if (!await deliveryScheduling.IsCompleteAsync(draft, ct)) return new(Error: Error(409, "delivery_slot_required_or_expired"));
        if (!CanPlaceWith(draft.Payment?.SystemName)) return new(Error: Error(409, "native_checkout_disabled"));
        if (!await offlineEligibility.SupportsAsync(native, draft)) return new(Error: Error(409, "checkout_requires_browser"));
        if (native.IsShippingRequired)
        {
            var offered = await checkoutOptions.QuoteShipping(native, draft.ShippingAddressId!.Value, ct);
            if (offered?.Count(x => x.Id == draft.Shipping!.Id &&
                string.Equals(x.Provider, draft.Shipping.Provider, StringComparison.OrdinalIgnoreCase) &&
                x.Rate == draft.Shipping.Rate) != 1) return new(Error: Error(409, "shipping_rate_changed"));
        }
        var warnings = new List<string>();
        var validating = new ValidatingCartEvent(native, warnings);
        await events.PublishAsync(validating);
        if (validating.Result != null || warnings.Count > 0) return new(Error: Error(422, "checkout_native_validation_failed"));
        var payment = new ProcessPaymentRequest { CustomerId = request.Customer.Id, StoreId = request.StoreId,
            OrderGuid = id, PaymentMethodSystemName = draft.Payment!.SystemName,
            DeliveryReservationId = draft.DeliveryReservationId, DeliveryReservationVersion = draft.DeliveryReservationVersion };
        var (validationWarnings, _) = await processing.ValidateOrderPlacementAsync(payment, customer: request.Customer);
        if (validationWarnings.Count > 0)
        {
            var problem = new ProblemDetails { Status = 422, Title = "checkout_native_validation_failed" };
            problem.Extensions["warnings"] = validationWarnings;
            return new(Error: UnprocessableEntity(problem));
        }
        var total = await calculations.GetShoppingCartTotalAsync(native, new ShoppingCartTotalOptions { UseRequestCache = false });
        if (total.Total == null) return new(Error: Error(422, "checkout_total_unavailable"));
        // Use the denomination attached to the actual calculated Money, not the
        // customer's display currency or an independently inferred current setting.
        var baseCurrencyCode = total.Total.Value.Currency?.CurrencyCode;
        if (string.IsNullOrWhiteSpace(baseCurrencyCode) || baseCurrencyCode != currencies.PrimaryCurrency?.CurrencyCode)
            return new(Error: Error(409, "checkout_currency_changed"));
        if (OnlineCheckoutPolicy.IsSupported(draft.Payment?.SystemName) &&
            !OnlineCheckoutPolicy.IsValidAmount(total.Total.Value.Amount, baseCurrencyCode))
            return new(Error: Error(422, "online_payment_requires_whole_rial_total"));
        return new(draft, new CheckoutReviewDto(id, draft.Revision, baseCurrencyCode,
            total.Total.Value.Amount, draft.PreparedCartFingerprint, true)
        {
            DeliverySelection = await deliveryScheduling.SelectedAsync(draft, ct)
        });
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

    private async Task<CheckoutSessionDto> ToDto(CheckoutDraft draft, CartStateDto state, ShoppingCart native, CancellationToken ct)
    {
        var dto = await sessionState.ToDto(draft, state, native, ct,
            () => Url.RouteUrl("Checkout") ?? Url.Content("~/checkout") ?? "/checkout");
        var attempt = await ReadAttempt(ct);
        Guid? recoveryId = attempt?.SessionId == draft.Id ||
            (attempt?.Status == "started" && !await OrderExists(attempt.SessionId, ct))
            ? attempt!.SessionId : null;
        if (recoveryId == null && await StorefrontScope.Orders(db, request.Customer, request.StoreId)
            .AsNoTracking().AnyAsync(x => x.OrderGuid == draft.Id, ct))
            recoveryId = draft.Id;

        bool prepared = draft.PreparedCartFingerprint != null;
        bool apiEligible = recoveryId == null && dto.ReadyForReview && draft.Payment != null &&
            CanPlaceWith(draft.Payment.SystemName) && await offlineEligibility.SupportsAsync(native, draft);
        // Eligibility is not a quote: only GET review supplies a confirmable amount/fingerprint.
        return dto with
        {
            ShippingMethod = dto.ShippingMethod == null ? null : StorefrontCurrencyDisplay.Shipping(currencies, dto.ShippingMethod),
            ReviewPrepared = prepared,
            CanPrepareReview = apiEligible && !prepared,
            CanReadReview = apiEligible && prepared,
            RequiresBrowserSession = recoveryId == null && !apiEligible && dto.ReadyForReview,
            NextAction = CheckoutSessionState.NextAction(dto.CurrentStep, dto.ReadyForReview, prepared, apiEligible, recoveryId),
            ConfirmationSessionId = recoveryId
        };
    }
}
