using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using BonakMarket.StorefrontApi.Security;
using System.Reflection;

namespace BonakMarket.StorefrontApi.Swagger;

/// <summary>Documents known top-level problem codes without closing the set of possible values.</summary>
internal sealed class StorefrontErrorResponses(OpenApiOperation operation)
{
    internal const string Extension = "x-error-codes";
    private readonly Dictionary<int, List<string>> _codes = [];

    internal void Apply(MethodInfo action, string route, string method)
    {
        Add(500, "internal_error");
        if (operation.RequestBody != null)
            Add(415, "request_failed");

        if (route.StartsWith("checkout/"))
            CheckoutErrorCodes.Apply(route, method, Add);
        else
            AddBusinessErrors(route, method);

        Add(400, "invalid_request", "validation_failed");
        AddSecurity(action, route.Split('/')[0], method);
        foreach (var status in _codes.Keys)
        {
            string key = status.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!operation.Responses.ContainsKey(key))
            {
                operation.Responses.Add(key, new OpenApiResponse
                {
                    Description = Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(status) + "."
                });
            }
        }

        if (action.IsDefined(typeof(CreateGuestCartAttribute), true))
        {
            var response = operation.Responses["429"];
            response.Headers ??= new Dictionary<string, OpenApiHeader>();
            response.Headers["Retry-After"] = new OpenApiHeader
            {
                Description = "Seconds until another guest cart creation attempt.",
                Schema = new OpenApiSchema { Type = "integer", Minimum = 0 }
            };
        }

        foreach (var (key, response) in operation.Responses)
        {
            if (!int.TryParse(key, out int status) || status is < 400 or >= 600)
                continue;

            if (!_codes.TryGetValue(status, out var codes))
            {
                codes = [status switch
                {
                    404 => "not_found",
                    409 => "conflict",
                    422 => "validation_failed",
                    429 => "rate_limited",
                    _ => "request_failed"
                }];
            }

            var values = new OpenApiArray();
            foreach (string code in codes)
                values.Add(new OpenApiString(code));
            response.Extensions[Extension] = values;
            response.Description += " Known codes: " + string.Join(", ", codes) + ".";
        }
    }

    private void Add(int status, params string[] codes)
    {
        if (!_codes.TryGetValue(status, out var values))
            _codes[status] = values = [];
        foreach (string code in codes)
        {
            if (!values.Contains(code))
                values.Add(code);
        }
    }

    private void AddSecurity(MethodInfo action, string section, string method)
    {
        bool catalog = action.IsDefined(typeof(PublicCatalogAttribute), true);
        bool guest = action.IsDefined(typeof(AllowGuestCartAttribute), true);
        bool create = action.IsDefined(typeof(CreateGuestCartAttribute), true);
        bool merge = action.IsDefined(typeof(MergeGuestCartAttribute), true);

        Add(400, "https_required");
        Add(401, "invalid_access_token");
        Add(403, "permission_denied", "identity_mismatch", "shop_access_denied");
        Add(503, "store_unavailable");
        if (!catalog && !guest && !create)
            Add(401, "authentication_required");
        if (create || merge)
            Add(403, "guest_cart_context_required");
        if (create || merge || guest || catalog)
            Add(403, "guest_cart_disabled");
        if (guest || merge)
            Add(401, "guest_cart_token_required");
        if (catalog || guest || merge)
        {
            Add(401, "invalid_guest_cart_token");
            Add(503, "guest_cart_unavailable");
        }
        if (create || guest || catalog)
            Add(429, "guest_cart_rate_limited");

        // GuestCartMiddleware also locks authenticated cart, wishlist, checkout and order mutations.
        if (catalog || guest || merge || (!create && method != "GET" && section is "cart" or "wishlist" or "checkout" or "orders"))
            Add(409, "cart_busy");
    }

    private void AddBusinessErrors(string route, string method)
    {
        switch (method + " " + route)
        {
            case "GET products":
                Add(422, "price_rank_candidate_limit_exceeded");
                Add(403, "price_access_denied");
                break;
            case "GET products/facets":
            case "GET me/frequently-purchased":
                Add(403, "price_access_denied");
                break;
            case "GET categories/{id}":
                Add(404, "category_not_found");
                break;
            case "GET brands/{id}":
                Add(404, "brand_not_found");
                break;
            case "GET pages/{id}":
                Add(404, "page_not_found");
                break;
            case "GET products/{id}":
            case "GET products/{id}/related":
            case "GET products/{productid}/reviews":
                Add(404, "product_not_found");
                break;
            case "POST products/{id}/quote":
                Add(403, "price_access_denied");
                AddSelectionErrors(quote: true);
                break;
            case "POST products/{productid}/reviews":
                Add(404, "product_not_found");
                Add(422, "invalid_review", "gdpr_consent_required", "captcha_validation_failed");
                break;
            case "PUT products/{productid}/reviews/{reviewid}/helpfulness":
                Add(403, "own_review_vote_not_allowed");
                Add(404, "product_not_found", "review_not_found");
                break;
            case "POST products/{productid}/share":
            case "POST wishlist/share":
                Add(403, route == "wishlist/share" ? "wishlist_sharing_disabled" : "product_sharing_disabled");
                if (route == "wishlist/share")
                    Add(422, "wishlist_empty");
                else
                    Add(404, "product_not_found");
                Add(422, "gdpr_consent_required", "email_required_for_sharing", "captcha_validation_failed");
                Add(429, "sharing_rate_limited");
                Add(503, "message_not_queued", "sharing_quota_unavailable");
                break;
            case "GET downloads/{id}":
                Add(404, "download_not_found");
                break;
            case "POST downloads/{id}/file":
            case "GET downloads/{id}/license":
                Add(403, method == "POST" ? "download_not_allowed" : "license_not_allowed");
                Add(404, "download_not_found", "file_not_found");
                if (method == "POST")
                    Add(422, "agreement_required");
                break;
            case "GET reward-points":
            case "PUT cart/reward-points":
                Add(403, "reward_points_disabled");
                break;
            case "POST recurring-payments/{id}/cancel":
                Add(403, "recurring_payment_cancellation_not_allowed");
                Add(404, "recurring_payment_not_found");
                break;
            case "POST cart/guest":
                Add(409, "guest_cart_creation_requires_anonymous");
                Add(503, "guest_cart_unavailable");
                break;
            case "POST cart/merge":
                Add(409, "guest_cart_merge_conflict");
                break;
            case "POST cart/items":
            case "POST wishlist/items":
                AddSelectionErrors();
                break;
            case "PUT cart/items/{id}":
            case "PUT wishlist/items/{id}":
                Add(400, "cart_update_required");
                Add(404, "cart_item_not_found");
                Add(409, "cart_activation_unsupported", "product_unavailable");
                break;
            case "DELETE cart/items/{id}":
            case "DELETE wishlist/items/{id}":
                Add(404, "cart_item_not_found");
                break;
            case "POST cart/items/{id}/wishlist":
            case "POST wishlist/items/{id}/cart":
                Add(404, "cart_item_not_found", "product_not_found");
                Add(422, "cart_validation_failed");
                break;
            case "GET cart/total":
                Add(422, "cart_validation_failed");
                break;
            case "POST cart/coupon":
                Add(422, "coupon_not_applicable");
                break;
            case "POST cart/gift-cards":
                Add(422, "gift_card_not_applicable");
                break;
            case "DELETE cart/gift-cards/{id}":
                Add(404, "gift_card_not_applied");
                break;
            default:
                AddOrderErrors(route, method);
                AddCustomerErrors(route, method);
                break;
        }
    }

    private void AddSelectionErrors(bool quote = false)
    {
        Add(400, "invalid_variants", "invalid_variant_attribute", "multiple_variant_values", "invalid_variant_value");
        Add(404, "product_not_found");
        // An invalid but well-formed quote is a 200 response with isValid=false.
        if (!quote)
        {
            Add(409, "product_requires_configuration", "unsupported_required_attribute");
            Add(422, "invalid_variants", "cart_validation_failed");
        }
    }

    private void AddOrderErrors(string route, string method)
    {
        if (route.StartsWith("orders/"))
            Add(404, "order_not_found");

        switch (route)
        {
            case "orders/{id}/cancel":
                Add(409, "order_cancellation_not_allowed");
                Add(503, "order_cancellation_unavailable");
                break;
            case "orders/{id}/reorder":
                Add(403, "reorder_not_allowed");
                break;
            case "orders/{id}/returns":
                Add(400, "invalid_return_items");
                Add(403, "returns_not_allowed");
                Add(422, "invalid_return_reason_or_action", "return_quantity_exceeded");
                break;
            case "returns/{id}":
                Add(404, "return_not_found");
                break;
            case "shipments/{id}":
                Add(404, "shipment_not_found");
                break;
            case "payments/{paymentid}":
                Add(404, "payment_not_found");
                break;
            case "orders/{orderid}/payments" when method == "POST":
                Add(400, "invalid_idempotency_key");
                Add(409, "idempotency_conflict", "payment_reservation_conflict", "order_not_payable");
                Add(503, "online_payment_unavailable", "payment_start_requires_reconciliation");
                break;
        }
    }

    private void AddCustomerErrors(string route, string method)
    {
        if (route.StartsWith("me/feedbacks"))
        {
            Add(404, "feedback_not_found");
            Add(422, "invalid_feedback");
            if (method == "POST")
                Add(409, "feedback_conflict");
            if (route.EndsWith("/messages"))
                Add(409, "feedback_closed");
        }
        else if (route.StartsWith("notifications/preferences"))
        {
            Add(409, "notification_preference_conflict");
            if (method == "PUT")
            {
                Add(400, "notification_preference_enabled_required");
                Add(404, "notification_preference_not_found");
            }
        }
        else if (route == "notifications/{id}/read")
        {
            Add(404, "notification_not_found");
        }
        else if (route.StartsWith("stock-subscriptions"))
        {
            if (method != "DELETE")
                Add(403, "stock_subscriptions_disabled");
            else
                Add(404, "subscription_not_found");
            if (method == "PUT")
                Add(422, "email_required_for_stock_notification", "subscription_not_allowed");
            if (method == "PUT" || route.EndsWith("/channel"))
                Add(404, "product_not_found");
            if (route.EndsWith("/channel"))
            {
                Add(409, "stock_subscription_conflict");
                if (method == "PUT")
                {
                    Add(400, "stock_channel_invalid");
                    Add(403, "stock_channel_unavailable");
                    Add(422, "stock_subscription_limit", "stock_verified_phone_required");
                }
            }
        }
        else if (route.StartsWith("saved-lists"))
        {
            Add(500, "saved_list_error");
            if (route != "saved-lists")
                Add(404, "saved_list_not_found");
            if (method != "GET")
                Add(409, "saved_list_conflict");
            if (route == "saved-lists" && method == "POST")
                Add(409, "saved_list_limit_reached");
            if ((route, method) is ("saved-lists", "POST") or ("saved-lists/{listid}", "PUT"))
            {
                Add(400, "invalid_saved_list_name");
                Add(409, "saved_list_name_exists");
            }
            if (route.EndsWith("/items"))
            {
                Add(400, "invalid_quantity", "invalid_variants");
                Add(404, "product_not_found");
                Add(409, "saved_list_item_limit_reached");
            }
            if (method == "PUT" && route.EndsWith("/{itemid}"))
                Add(400, "invalid_quantity");
            if (route.EndsWith("/{itemid}/cart"))
                AddSelectionErrors();
        }
    }
}
