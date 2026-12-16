using System.Text.Json;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;

namespace BonakMarket.StorefrontApi.Swagger;

/// <summary>Customer-facing operation documentation; no runtime behavior or global Swagger options.</summary>
internal static class StorefrontOperationDocumentation
{
    private static readonly Dictionary<string, (string Summary, string Description)> Operations = new()
    {
        ["GET brands"] = ("List brands", "Search visible localized brands with native pagination and sorting."),
        ["GET brands/{id}"] = ("Read brand", "Returns a visible brand by ID."),
        ["POST cart/guest"] = ("Create guest cart", "Omit both credentials. Store the returned guest cart token securely."),
        ["POST cart/merge"] = ("Merge guest cart", "Send both the JWT and guest token after login. Replace the local cart with the response."),
        ["GET cart"] = ("Read cart", "Returns the current complete cart snapshot."),
        ["GET cart/items"] = ("Read compact cart lines", "Legacy compact list. Prefer GET cart."),
        ["POST cart/items"] = ("Add cart item", "Add a product selection and replace the cart snapshot with the response."),
        ["GET cart/cross-sells"] = ("Read cart recommendations", "Returns bounded native cross-sell product cards for current cart items."),
        ["PUT cart/items/{id}"] = ("Update cart item", "Use the cart line ID, not the product ID. Supply quantity, active, or both."),
        ["DELETE cart/items/{id}"] = ("Remove cart item", "Removes the owned cart line and returns the complete cart."),
        ["GET cart/total"] = ("Read compact cart estimate", "Legacy estimate. Use GET cart; this is not a payable quote."),
        ["GET cart/free-shipping"] = ("Read free-shipping progress", "Read-only active cart progress in the working currency. Uses the native discounted subtotal and configured tax basis. The threshold is exclusive: remainingAmount can be zero at equality while thresholdExceeded is false. countryApplicable is null for an unknown restricted-country address; false means the threshold does not apply. isFreeShipping is the native exemption decision for the persisted shipping address, not a selected-provider quote or a provisional checkout address. Null amounts mean not applicable or unavailable. Refresh after cart or address changes."),
        ["POST cart/coupon"] = ("Apply coupon", "Validates the coupon through native cart rules and returns the updated cart."),
        ["DELETE cart/coupon"] = ("Remove coupon", "Returns the cart without the applied discount coupon."),
        ["POST cart/items/{id}/wishlist"] = ("Transfer cart line to wishlist", "Returns both snapshots. The native move/copy policy determines sourceRemoved."),
        ["POST cart/gift-cards"] = ("Apply gift card", "Returns the updated cart. The full gift card code is never returned."),
        ["DELETE cart/gift-cards"] = ("Clear gift cards", "Removes applied gift cards and returns the updated cart."),
        ["DELETE cart/gift-cards/{id}"] = ("Remove gift card", "Use the applied gift card ID from the cart snapshot."),
        ["PUT cart/reward-points"] = ("Set reward-point usage", "Changes the native reward-point preference and returns the cart."),
        ["GET saved-lists"] = ("List saved shopping lists", "Private customer/store lists with item counts. Requires customer JWT."),
        ["POST saved-lists"] = ("Create saved list", "Creates an empty list. Names must be unique within the current customer and store."),
        ["GET saved-lists/{listid}"] = ("Read saved list", "Returns a list and a bounded page of selections. Product data is live and omitted for inaccessible products."),
        ["PUT saved-lists/{listid}"] = ("Rename saved list", "Sets the name of an owned list."),
        ["DELETE saved-lists/{listid}"] = ("Delete saved list", "Deletes the list and its selections without changing cart or wishlist."),
        ["GET saved-lists/{listid}/notifications"] = ("Read saved-list alert preferences", "Reads the private list's three opt-in settings; defaults are false."),
        ["PUT saved-lists/{listid}/notifications"] = ("Set saved-list alert preferences", "Replaces all three explicit boolean opt-ins. Effective in-app delivery also requires global and store policy. First observation establishes a silent baseline; alerts are evaluated asynchronously. No historical replay, SMS or email for these list events."),
        ["POST saved-lists/{listid}/items"] = ("Set saved selection", "Adds a product and variant selection or sets the existing selection quantity. Does not increment the quantity on replay."),
        ["PUT saved-lists/{listid}/items/{itemid}"] = ("Set saved quantity", "Sets the desired quantity using the saved item ID, not the product ID."),
        ["DELETE saved-lists/{listid}/items/{itemid}"] = ("Delete saved selection", "Removes the owned selection, including unavailable products."),
        ["POST saved-lists/{listid}/items/{itemid}/cart"] = ("Copy saved selection to cart", "Uses native cart validation and retains the list. Not retry-safe; reload the cart after an ambiguous response."),
        ["POST saved-lists/{listid}/cart"] = ("Copy saved list to cart", "Non-atomic copy in item ID order. Stops at the first rejection; response includes added, rejected and not_attempted outcomes. Reload cart when reloadCartRequired is true. Do not retry the whole list blindly."),
        ["GET products"] = ("List products", "Search, filter, sort and page visible products."),
        ["GET products/suggestions"] = ("Read search suggestions", "Bounded instant search suggestions, without paging."),
        ["GET products/facets"] = ("Read product filter facets", "Returns counts and bounds for the same catalog filters."),
        ["GET products/{id}"] = ("Read product detail", "Returns a visible product and its purchase rules."),
        ["GET products/{id}/related"] = ("Read related products", "Returns bounded native related-product cards; preserves configured ranking."),
        ["POST products/{id}/quote"] = ("Quote product selection", "Read-only native price and validation for the requested selection."),
        ["GET categories"] = ("List categories", "Use parentId=0 for root categories or omit for a flat list."),
        ["GET categories/{id}"] = ("Read category", "Returns one visible category by ID."),
        ["GET checkout/readiness"] = ("Read legacy checkout readiness", "Legacy browser preflight; prefer sessions."),
        ["POST checkout/start"] = ("Start legacy checkout", "Legacy browser preflight; prefer sessions."),
        ["GET checkout/shipping-options"] = ("Read legacy shipping options", "Legacy browser preflight; prefer sessions."),
        ["GET checkout/payment-methods"] = ("Read legacy payment methods", "Legacy browser preflight; prefer sessions."),
        ["POST checkout/sessions"] = ("Create or resume checkout", "Creates or resumes the current customer/store draft."),
        ["GET checkout/sessions/current"] = ("Read current checkout", "Recover current selections and revision after app restart."),
        ["GET checkout/sessions/{id}"] = ("Read checkout session", "Returns the owned session and its nextAction."),
        ["DELETE checkout/sessions/{id}"] = ("Abandon checkout", "Requires revision; does not cancel an order or unresolved placement."),
        ["PUT checkout/sessions/{id}/addresses"] = ("Select checkout addresses", "Use customer-owned address IDs and the latest revision."),
        ["GET checkout/sessions/{id}/attributes"] = ("Read checkout attributes", "Reads configured native checkout options before preparing review."),
        ["PUT checkout/sessions/{id}/attributes"] = ("Select checkout attributes", "Replace choices using the current session revision and configuration revision."),
        ["GET checkout/sessions/{id}/shipping-options"] = ("List shipping options", "Requires current address selection; rates are in the working currency."),
        ["PUT checkout/sessions/{id}/shipping-method"] = ("Select shipping method", "Echo method ID, provider, observed rate, currency and latest revision."),
        ["GET checkout/sessions/{id}/delivery-slots"] = ("List delivery slots", "Returns the native calendar for the selected method. Availability is not a reservation."),
        ["PUT checkout/sessions/{id}/delivery-slot"] = ("Reserve delivery slot", "Holds or replaces a slot atomically. Use returned hold expiration and revision."),
        ["DELETE checkout/sessions/{id}/delivery-slot"] = ("Clear delivery slot", "Releases the provisional hold with the latest revision."),
        ["GET checkout/sessions/{id}/payment-methods"] = ("List checkout payment methods", "Requires shipping and any mandatory delivery slot to be complete."),
        ["PUT checkout/sessions/{id}/payment-method"] = ("Select payment method", "Send the system name returned by payment-methods and the latest revision."),
        ["POST checkout/sessions/{id}/review"] = ("Prepare checkout review", "Prepares native state, then use a separate GET review."),
        ["GET checkout/sessions/{id}/review"] = ("Read checkout quote", "Returns the authoritative observed amount and fingerprint."),
        ["POST checkout/sessions/{id}/confirm"] = ("Confirm order", "Use a stable UUID idempotency key and the accepted review."),
        ["GET checkout/sessions/{id}/confirmation"] = ("Recover order confirmation", "Read the durable outcome before attempting another checkout."),
        ["GET me/summary"] = ("Read customer summary", "Returns the authenticated customer's commerce summary."),
        ["GET me/frequently-purchased"] = ("List frequently purchased products", "Ranks the customer's visible purchase history using native qualifying orders."),
        ["GET me/reviews"] = ("List my reviews", "Search and filter the authenticated customer's review history."),
        ["GET downloads"] = ("List downloadable purchases", "Pages the customer's owned downloads."),
        ["GET downloads/{id}"] = ("Read download details", "Use the order item GUID, not the product ID. Returns available versions and agreement."),
        ["POST downloads/{id}/file"] = ("Download purchased file", "Use order item GUID; agree=true when required and optional version. Counts a successful download. May redirect to an HTTPS file."),
        ["GET downloads/{id}/license"] = ("Download license", "Use order item GUID. Returns a file or HTTPS redirect when eligible."),
        ["GET me/feedbacks"] = ("List private feedback", "Current customer and store only. Status: 1 waiting for staff, 2 waiting for customer, 3 closed."),
        ["POST me/feedbacks"] = ("Create private feedback", "Type: 1 suggestion, 2 complaint, 3 order issue, 4 payment issue, 5 delivery issue, 6 general. Use a stable UUID requestKey. Replaying the same payload returns the same ticket; another payload conflicts."),
        ["GET me/feedbacks/{id}"] = ("Read private conversation", "Returns the ticket and paged plain-text messages in ascending message ID order."),
        ["POST me/feedbacks/{id}/messages"] = ("Reply to private feedback", "Send the last observed revision. Closed tickets reject replies; reload after 409 before retrying."),
        ["POST me/feedbacks/{id}/close"] = ("Close private feedback", "Send the last observed revision."),
        ["POST me/feedbacks/{id}/reopen"] = ("Reopen private feedback", "Send the last observed revision; the conversation waits for staff."),
        ["GET notifications/preferences"] = ("Read notification preferences", "Private customer/store rules. enabled is the stored choice; allowedByStorePolicy is the administrator ceiling. Supports order_status/in_app and order_status/sms independently. SMS requires administrator activation and a verified phone; allowedByStorePolicy does not guarantee delivery."),
        ["PUT notifications/preferences/{category}/{channel}"] = ("Set notification preference", "Use category order_status and channel in_app or sms. Replace with an explicit boolean enabled. No notification history is removed; no historical replay."),
        ["GET notifications"] = ("List notifications", "Private order, direct product and saved-list milestone history for the current customer and store. Product alerts have productId and null orderId. Saved-list alerts additionally include shoppingListId and shoppingListItemId; these identify the historical subject, which may have been deleted. Order alerts omit the product/list identifiers. Filter isRead or omit it; newest first with standard paging."),
        ["GET notifications/unread-count"] = ("Count unread notifications", "Returns the current visible unread count without marking anything read."),
        ["PUT notifications/{id}/read"] = ("Mark notification read", "Bodyless and idempotent. Preserves the first-read timestamp. Returns 204 or scoped 404."),
        ["PUT notifications/read-all"] = ("Mark all notifications read", "Bodyless. Acknowledges visible unread rows matched by the update statement; later notifications remain unread."),
        ["GET orders"] = ("List orders", "Pages owned order history with historical totals and delivery windows."),
        ["GET orders/{id}"] = ("Read order detail", "Returns owned order, historical amounts, line items, shipments and allowed actions."),
        ["GET orders/{id}/payment-status"] = ("Read order payment status", "Read-only native order status; does not verify or capture at the bank."),
        ["GET orders/{id}/browser-actions"] = ("Read browser order actions", "Returns native browser links. Native browser authentication is required."),
        ["POST orders/{id}/cancel"] = ("Cancel an order", "Cancels an eligible owned pending cash-on-delivery order. No request body or refund. Repeating a committed cancellation returns its native status."),
        ["POST orders/{id}/reorder"] = ("Reorder products", "Adds native eligible items to the current cart; returns the cart, not a new order."),
        ["GET recurring-payments"] = ("List recurring payments", "Pages the customer's recurring payment records."),
        ["POST recurring-payments/{id}/cancel"] = ("Cancel recurring payment", "Uses native cancellation rules for an owned recurring payment. Returns 204."),
        ["GET returns"] = ("List returns", "Pages owned return requests with native status; pending statusId is zero."),
        ["GET returns/{id}"] = ("Read return", "Returns an owned return case."),
        ["GET orders/{id}/return-options"] = ("Read return options", "Returns allowed reasons, actions and remaining returnable quantities."),
        ["POST orders/{id}/returns"] = ("Create returns", "Uses native return validation and returns committed cases."),
        ["GET products/{productid}/reviews"] = ("List product reviews", "Pages approved visible product reviews; filter and sort using documented query options."),
        ["POST products/{productid}/reviews"] = ("Submit product review", "Submit form fields with rating, title and review text. Approval may be pending; consent and CAPTCHA depend on settings."),
        ["PUT products/{productid}/reviews/{reviewid}/helpfulness"] = ("Vote on review", "Set helpfulness on an eligible review; returns the native vote result."),
        ["GET reward-points"] = ("Read reward points", "Current balance plus filtered paged history; filtering does not change the balance."),
        ["POST products/{productid}/share"] = ("Share product", "Submit form data; consent, CAPTCHA and rate limits may apply. 202 means queued, not delivered."),
        ["POST wishlist/share"] = ("Share wishlist", "Submit form data; consent, CAPTCHA and rate limits may apply. 202 means queued, not delivered."),
        ["GET orders/{orderid}/shipments"] = ("List order shipments", "Returns finite shipments belonging to the owned order."),
        ["GET shipments/{id}"] = ("Read shipment", "Returns an owned shipment and its line quantities."),
        ["GET stock-subscriptions/{productid}/channel"] = ("Read stock notification channel", "Returns the owned subscription, if any, and available channel choices in the current store. New channels require opt-in and admin activation."),
        ["PUT stock-subscriptions/{productid}/channel"] = ("Select stock notification channel", "Select one of email, in_app or sms. Changes replace the subscription ID; cancel by the current ID through DELETE stock-subscriptions/{id}. SMS requires a verified phone. No fallback to another channel."),
        ["GET stock-subscriptions"] = ("List stock subscriptions", "Pages owned subscriptions; inStock uses native catalog sellability."),
        ["PUT stock-subscriptions/{productid}"] = ("Subscribe to stock", "Subscribe to a product by product ID. Successful response is 204."),
        ["DELETE stock-subscriptions/{id}"] = ("Remove stock subscription", "Use subscription ID from the list, not product ID. Returns 204."),
        ["GET bootstrap"] = ("Read storefront configuration", "Returns public storefront settings including working currency and feature availability."),
        ["GET pages"] = ("List content pages", "Pages visible CMS content with search and ordering."),
        ["GET pages/{id}"] = ("Read content page", "Returns a visible content page."),
        ["GET orders/{orderid}/payments"] = ("List order payment attempts", "Read-only owned attempt history, without gateway token replay."),
        ["POST orders/{orderid}/payments"] = ("Start order payment", "Use a stable attempt key; only the initial committed start can return a handoff."),
        ["GET payments/{paymentid}"] = ("Read payment attempt", "Read an owned attempt by public GUID; does not verify at the bank."),
        ["GET wishlist"] = ("Read wishlist", "Returns the complete owned wishlist snapshot."),
        ["GET wishlist/items"] = ("Read compact wishlist lines", "Legacy compact list. Prefer GET wishlist."),
        ["POST wishlist/items"] = ("Add wishlist item", "Returns the updated wishlist snapshot."),
        ["PUT wishlist/items/{id}"] = ("Update wishlist item", "Use wishlist line ID and requested quantity or active flag."),
        ["DELETE wishlist/items/{id}"] = ("Remove wishlist item", "Removes an owned wishlist line and returns the updated snapshot."),
        ["POST wishlist/items/{id}/cart"] = ("Transfer wishlist line to cart", "Returns both updated snapshots and native sourceRemoved flag.")
    };

    internal static IReadOnlyCollection<string> DocumentedOperations => Operations.Keys;

    internal static void Apply(OpenApiOperation operation, string route, string method)
    {
        if (Operations.TryGetValue(method + " " + route, out var documentation))
        {
            if (string.IsNullOrWhiteSpace(operation.Summary)) operation.Summary = documentation.Summary;
            if (string.IsNullOrWhiteSpace(operation.Description)) operation.Description = documentation.Description;
        }

        // Preserve the more specific authorization, pricing and recovery descriptions.
        if (operation.Security.Count == 0)
            operation.Description += " No authentication required.";
        else if (operation.Security.Any(x => x.Count == 0))
            operation.Description += " Anonymous access is supported; authenticated prices may differ.";
        else if (operation.Security.Any(x => x.Count > 1))
            operation.Description += " Both Bearer and X-Guest-Cart-Token are required.";
        else if (operation.Security.Count > 1)
            operation.Description += " Use either Bearer or X-Guest-Cart-Token, not both.";
        else
            operation.Description += " Customer Bearer authentication required.";

        foreach (var parameter in operation.Parameters)
        {
            parameter.Description ??= parameter.Name switch
            {
                "page" => "One-based page number.",
                "pageSize" => "Items per page.",
                "search" => "Optional resource-specific search term.",
                "sort" => "Supported sort value; native default if omitted.",
                "fromDateUtc" => "Inclusive ISO 8601 lower bound.",
                "toDateUtc" => "Exclusive ISO 8601 upper bound.",
                "revision" => "Current checkout session revision.",
                "Idempotency-Key" => "Stable UUID for this operation; reuse the original key on recovery.",
                "categoryIds" or "brandIds" or "specificationOptionIds" => "Repeat the query parameter for each selected positive ID.",
                "minPrice" or "maxPrice" => "Inclusive catalog amount in current working currency.",
                "inStock" => "Native catalog sellability, including allowed backorders.",
                _ when parameter.In == ParameterLocation.Path => "Identifier of the requested resource.",
                _ => "Optional filter or operation input; see schema for valid values."
            };
        }

        var request = RequestExample(route, method);
        if (request != null && operation.RequestBody != null)
        {
            foreach (var media in operation.RequestBody.Content.Values)
                media.Example = Json(request);
        }
    }

    private static string RequestExample(string route, string method) => (method, route) switch
    {
        ("POST", "cart/items" or "wishlist/items" or "saved-lists/{listid}/items") => """{"productId":37,"quantity":2,"variants":[]}""",
        ("POST", "me/feedbacks") => """{"requestKey":"00000000-0000-4000-8000-000000000003","subject":"Delivery question","type":5,"orderId":37,"message":"When will my order arrive?"}""",
        ("POST", "me/feedbacks/{id}/messages") => """{"revision":2,"message":"Thank you for the update."}""",
        ("POST", "me/feedbacks/{id}/close" or "me/feedbacks/{id}/reopen") => """{"revision":2}""",
        ("POST", "saved-lists") => """{"name":"Weekly purchase"}""",
        ("PUT", "saved-lists/{listid}") => """{"name":"Monthly purchase"}""",
        ("PUT", "saved-lists/{listid}/notifications") => """{"backInStock":true,"priceDrop":true,"discount":false}""",
        ("PUT", "saved-lists/{listid}/items/{itemid}") => """{"quantity":3}""",
        ("PUT", "stock-subscriptions/{productid}/channel") => """{"channel":"sms"}""",
        ("PUT", "notifications/preferences/{category}/{channel}") => """{"enabled":false}""",
        ("PUT", "cart/items/{id}" or "wishlist/items/{id}") => """{"quantity":3,"active":true}""",
        ("POST", "cart/coupon" or "cart/gift-cards") => """{"code":"EXAMPLE-CODE"}""",
        ("PUT", "cart/reward-points") => """{"use":true}""",
        ("POST", "products/{id}/quote") => """{"quantity":2,"variants":[]}""",
        ("PUT", "checkout/sessions/{id}/addresses") => """{"revision":1,"billingAddressId":12,"shippingAddressId":12}""",
        ("PUT", "checkout/sessions/{id}/attributes") => """{"revision":1,"configurationRevision":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","choices":[{"attributeId":12,"valueId":21}]}""",
        ("PUT", "checkout/sessions/{id}/shipping-method") => """{"revision":2,"shippingMethodId":1,"provider":"Example.Provider","observedRate":25000,"currencyCode":"IRT"}""",
        ("PUT", "checkout/sessions/{id}/delivery-slot") => """{"revision":3,"deliverySlotId":15}""",
        ("PUT", "checkout/sessions/{id}/payment-method") => """{"revision":4,"systemName":"Example.Payment"}""",
        ("POST", "checkout/sessions/{id}/review") => """{"revision":5}""",
        ("POST", "checkout/sessions/{id}/confirm") => """{"revision":6,"expectedOrderTotal":125000,"currencyCode":"IRT","cartFingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","acceptTerms":true}""",
        ("POST", "orders/{id}/returns") => """{"reason":"Example reason","action":"Example action","comments":"Example comment","items":[{"orderItemId":15,"quantity":1}]}""",
        ("POST", "products/{productid}/reviews") => """{"title":"Example review","reviewText":"Example review text","rating":4,"gdprConsent":true}""",
        ("PUT", "products/{productid}/reviews/{reviewid}/helpfulness") => """{"wasHelpful":true}""",
        ("POST", "products/{productid}/share" or "wishlist/share") => """{"friendEmail":"friend@example.invalid","personalMessage":"Example message","gdprConsent":true}""",
        _ => null
    };

    internal static IOpenApiAny Json(string value)
    {
        using var document = JsonDocument.Parse(value);
        return Convert(document.RootElement);
    }

    private static IOpenApiAny Convert(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var obj = new OpenApiObject();
                foreach (var property in value.EnumerateObject())
                    obj.Add(property.Name, Convert(property.Value));
                return obj;
            case JsonValueKind.Array:
                var array = new OpenApiArray();
                foreach (var item in value.EnumerateArray()) array.Add(Convert(item));
                return array;
            case JsonValueKind.String: return new OpenApiString(value.GetString());
            case JsonValueKind.Number:
                return value.TryGetInt32(out int number) ? new OpenApiInteger(number) : new OpenApiDouble(value.GetDouble());
            case JsonValueKind.True: return new OpenApiBoolean(true);
            case JsonValueKind.False: return new OpenApiBoolean(false);
            default: return new OpenApiNull();
        }
    }
}
