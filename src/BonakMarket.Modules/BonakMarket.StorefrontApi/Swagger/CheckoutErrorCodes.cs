namespace BonakMarket.StorefrontApi.Swagger;

/// <summary>Checkout problems grouped by the draft, reservation and review checks each action executes.</summary>
internal static class CheckoutErrorCodes
{
    internal static void Apply(string route, string method, Action<int, string[]> add)
    {
        switch (route)
        {
            case "checkout/start":
                add(422, ["profile_guild_required", "cart_empty", "cart_validation_failed"]);
                return;
            case "checkout/shipping-options":
                add(404, ["address_not_found"]);
                add(422, ["profile_guild_required", "cart_empty", "invalid_shipping_address", "shipping_unavailable"]);
                return;
            case "checkout/payment-methods":
                add(422, ["profile_guild_required", "cart_empty"]);
                return;
            case "checkout/sessions":
                add(409, ["checkout_attempt_requires_reconciliation", "delivery_reservation_conflict"]);
                add(422, ["checkout_not_ready"]);
                return;
            case "checkout/sessions/{id}/confirmation":
                add(404, ["checkout_attempt_not_found"]);
                return;
            case "checkout/sessions/current":
            case "checkout/sessions/{id}":
                add(404, ["checkout_session_not_found"]);
                if (method == "DELETE")
                    add(409, ["stale_checkout_revision", "checkout_attempt_requires_reconciliation", "delivery_reservation_conflict"]);
                return;
        }

        const string prefix = "checkout/sessions/{id}/";
        if (!route.StartsWith(prefix, StringComparison.Ordinal))
            return;

        string step = route[prefix.Length..];
        add(404, ["checkout_session_not_found"]);
        if (step is "review" or "confirm")
        {
            add(409, ["native_checkout_disabled", "checkout_attempt_requires_reconciliation", "stale_checkout_revision",
                "checkout_requires_browser", "shipping_rate_changed", "delivery_slot_required_or_expired"]);
            if (method == "GET" || step == "confirm")
            {
                // Both operations read the prepared snapshot through CheckoutReviewService.
                add(409, ["checkout_attempt_exists", "checkout_review_stale", "checkout_currency_changed"]);
                add(422, ["checkout_native_validation_failed", "checkout_total_unavailable", "online_payment_requires_whole_rial_total"]);
                if (step == "confirm")
                {
                    add(400, ["invalid_idempotency_key"]);
                    add(409, ["idempotency_conflict", "order_already_exists", "order_total_or_cart_changed", "minimum_order_interval"]);
                    add(422, ["checkout_confirmation_required"]);
                }
                return;
            }
        }

        // LoadCurrent checks the revision only when a mutation supplies it.
        add(409, ["checkout_session_expired", "checkout_review_prepared_restart_to_edit", "checkout_cart_changed", "checkout_address_changed"]);
        if (method != "GET")
            add(409, ["stale_checkout_revision"]);
        add(422, ["checkout_not_ready"]);

        switch (step)
        {
            case "addresses":
                add(404, ["address_not_found"]);
                add(409, ["delivery_reservation_conflict"]);
                add(422, ["checkout_addresses_required", "invalid_checkout_address"]);
                break;
            case "shipping-options":
                add(422, ["checkout_addresses_required", "shipping_unavailable"]);
                break;
            case "shipping-method":
                add(422, ["shipping_not_required", "checkout_addresses_required", "shipping_option_unavailable"]);
                add(409, ["shipping_rate_changed", "delivery_reservation_conflict"]);
                break;
            case "delivery-slots":
            case "delivery-slot":
                add(409, ["delivery_reservation_conflict"]);
                add(503, ["delivery_scheduling_retry_required"]);
                if (method != "DELETE")
                    add(409, ["delivery_scheduling_unavailable", "shipping_option_unavailable"]);
                if (method == "PUT")
                    add(409, ["delivery_slot_unavailable"]);
                break;
            case "attributes":
                add(409, ["checkout_attributes_unsupported"]);
                if (method == "PUT")
                {
                    add(409, ["checkout_attempt_requires_reconciliation", "checkout_attributes_changed", "delivery_reservation_conflict"]);
                    add(422, ["checkout_attributes_invalid"]);
                }
                break;
            case "payment-methods":
            case "payment-method":
                add(422, ["checkout_shipping_required", "delivery_slot_required_or_expired"]);
                if (method == "PUT")
                {
                    add(409, ["shipping_rate_changed"]);
                    add(422, ["payment_not_required", "payment_method_unavailable"]);
                }
                break;
            case "review":
                add(409, ["checkout_review_already_prepared", "checkout_attributes_changed"]);
                add(422, ["checkout_selection_required"]);
                break;
        }
    }
}
