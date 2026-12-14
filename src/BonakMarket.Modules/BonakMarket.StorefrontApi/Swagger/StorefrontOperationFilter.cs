using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Any;
using System.Text.Json;
using BonakMarket.StorefrontApi.Models;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Swagger;

/// <summary>Uses the same public catalog metadata as the runtime authorization filter.</summary>
internal sealed class StorefrontOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath;
        if (context.ApiDescription.GroupName != StorefrontSwaggerConfiguration.DocumentName ||
            !StorefrontSwaggerConfiguration.IsStorefrontPath(path)) return;

        var route = path.Substring("api/storefront/v1/".Length).TrimEnd('/').ToLowerInvariant();
        var method = context.ApiDescription.HttpMethod;
        var section = route.Split('/')[0];
        var tag = route.EndsWith("/share") ? "Sharing" :
            route.StartsWith("me/feedbacks") ? "Feedback" :
            route.Contains("/reviews") ? "Reviews" :
            route.Contains("/return-options") || route.Contains("/returns") ? "Returns" :
            route.Contains("/shipments") ? "Shipments" :
            route.Contains("/payments") ? "Payments" : null;
        operation.Tags = new List<OpenApiTag> { new() { Name = tag ?? (section switch
        {
            "products" => "Products",
            "categories" => "Categories",
            "brands" => "Brands",
            "cart" => "Cart",
            "orders" => "Orders",
            "notifications" => "Notifications",
            "wishlist" => "Wishlist",
            "saved-lists" => "Saved Lists",
            "reward-points" => "Reward Points",
            "stock-subscriptions" => "Stock Subscriptions",
            "checkout" => "Checkout",
            "returns" => "Returns",
            "shipments" => "Shipments",
            "recurring-payments" => "Recurring Payments",
            "downloads" => "Downloads",
            "bootstrap" => "Storefront",
            "pages" => "Pages",
            "me" => "Customer Services",
            "payments" => "Payments",
            _ => "Commerce"
        }) } };
        DescribeOperation(operation, route);
        DescribeCartAndPriceContracts(operation, route, method);
        DescribeCheckoutAndOrderContracts(operation, route, method);
        // Use the route template and verb (not overloaded CLR method names).
        operation.OperationId = "Storefront_" + method + "_" +
            route.Replace('/', '_').Replace("{", "").Replace("}", "").Replace(":", "_");
        ApplySecurity(operation, context);
        ApplyResponseMetadata(operation, route, section, method, tag);
        new StorefrontErrorResponses(operation).Apply(context.MethodInfo, route, method);
        DescribeProblemResponses(operation);
        NormalizeContract(operation, route, method);
        StorefrontOperationDocumentation.Apply(operation, route, method);
    }

    private static void DescribeOperation(OpenApiOperation operation, string route)
    {
        switch (route)
        {
            case "products":
                operation.Summary = "List and search products";
                operation.Description = "Optional search text (max 200 characters), 1-based page (1–10000), pageSize (1–100). Filters: categoryIds, brandIds (repeat query parameter, OR within a dimension), minPrice, maxPrice, inStock, hasDiscount, hasTierPrice, showOnHomePage, isFeatured and specificationOptionIds (OR within an attribute; AND across attributes). For nonblank searches, omitted inStock follows admin availability settings; true selects sellable products, false selects unavailable products. PriceAsc/PriceDesc use native catalog prices before customer-specific pricing/tax. Send minPrice and maxPrice in the current working currency; the server converts bounds to base currency. DiscountDesc and ProfitMarginDesc use native indicative calculated prices; unavailable values sort last. These two sorts require at most 1000 matching products or return 422; narrow the filters. Price/discount/tier filtering and price sorting require price-display permission. List prices are indicative unit prices at pricingQuantity (the minimum supported order quantity). Use quote for the selected configuration. BestSellers sorts by purchased quantity during the last 90 days in the current store; only products with qualifying sales are returned. showOnHomePage=true uses native homepage display order unless an explicit sort is supplied. Retail price and saving use native pricing; per-item consumer price is nullable. hasTierPrice indicates a configured eligible quantity tier greater than one, not a guaranteed discount. isFeatured uses visible native category/brand mappings. profitMarginPercentage is the gross resale margin using the same sale-unit native retail and final prices; nullable.";
                break;
            case "me/frequently-purchased":
                operation.Summary = "Frequently purchased products";
                operation.Description = "Bearer authentication required. Current customer's visible products purchased in qualifying orders during the last 365 days, ranked by distinct order count, then quantity, then product ID. Uses the same catalog filters, price permissions, includePrice and paging; the purchase-frequency ranking is fixed. Empty history returns an empty page.";
                break;
            case "products/suggestions":
                operation.Summary = "Instant search suggestions";
                operation.Description = "Optional search text (max 200 characters), optional limit (1–16, capped by admin settings). Disabled, empty, or too-short searches return 200 with empty items. No price or total count; items, categories and brands are independently limited. hasMore, hasMoreCategories and hasMoreBrands describe additional matches in each group. Images may be null or relative to the API origin.";
                break;
            case "products/facets":
                operation.Summary = "Available product filters";
                operation.Description = "Returns total matching products and category/brand counts for the same filters as the product list. Counts are conjunctive and use direct category mappings; lists may be truncated. Send search, categoryIds, brandIds, minPrice, maxPrice, inStock, hasDiscount, hasTierPrice, showOnHomePage, isFeatured and specificationOptionIds as needed. Specifications contains filterable attribute options and counts, truncated at 50 options. No paging, sorting or price projection. Price/discount/tier filters require price-display permission. Includes availability counts and nullable priceRange (current working currency, only when permitted). Counts and bounds respect all supplied filters; clear a filter to see its alternatives.";
                break;
            case "products/{id}":
                operation.Summary = "Product details and purchase options";
                operation.Description = "Includes variants, specifications, images, quantity rules and purchase capabilities. The list price is indicative; use quote for quantity/variant-specific price and validation.";
                break;
            case "products/{id}/quote":
                operation.Summary = "Calculate and validate a product selection";
                operation.Description = "Read-only quote for quantity and selected variant values. HTTP 200 can contain isValid=false and warnings; it never changes the cart or reserves stock. The cart remains authoritative.";
                break;
            case "categories":
                operation.Summary = "List visible categories";
                operation.Description = "Use parentId=0 for root categories, a positive parentId for direct children, or omit parentId for a flat paginated list. Includes localized name, image, hasChildren and showOnHomePage; use showOnHomePage to filter.";
                break;
            case "categories/{id}":
                operation.Summary = "Get a visible category";
                operation.Description = "Same item contract as the category list. Returns 404 for missing or inaccessible categories.";
                break;
            case "brands":
                operation.Summary = "List visible brands";
                operation.Description = "Localized name search, pagination and administrator display order. Includes nullable imageUrl.";
                break;
            case "brands/{id}":
                operation.Summary = "Get a visible brand";
                operation.Description = "Same item contract as the brand list. Returns 404 for missing or inaccessible brands.";
                break;
        }
    }

    private static void DescribeCartAndPriceContracts(OpenApiOperation operation, string route, string method)
    {
        if (method == "GET" && route is "cart/items" or "cart/total" or "wishlist/items")
        {
            operation.Deprecated = true;
            operation.Summary = "Legacy compact snapshot";
            operation.Description = route.StartsWith("wishlist")
                ? "Use GET /wishlist for the authoritative item and pricing snapshot. Retained for existing clients."
                : "Use GET /cart for the authoritative item and summary snapshot. Retained for existing clients.";
        }
        else if (method == "GET" && route == "cart")
        {
            operation.Summary = "Read the current cart snapshot";
            operation.Description = "Guest or customer cart. Monetary values are already in the working currency, with explicit currencyCode. Null pricing means unavailable or not permitted, not zero. EstimatedTotal is not a payable checkout quote; use the checkout session review. Apply the returned revision and replace the local snapshot after each mutation.";
        }
        else if (method == "GET" && route == "wishlist")
        {
            operation.Summary = "Read the current wishlist snapshot";
            operation.Description = "Customer wishlist with native selection prices in working currency when available. It is not a payable order or cart estimate.";
        }
        else if (method == "POST" && route.EndsWith("/reorder"))
        {
            operation.Summary = "Add a previous order to the current cart";
            operation.Description = "Returns the updated cart, not a new order. Native reorder can skip invalid items. reorder_quantity_incomplete means observed product quantities were not fully added; this is not a per-variant success report. Existing items and native validation remain authoritative.";
        }
        else if (method == "POST" && (route.EndsWith("/wishlist") || route.EndsWith("/cart")) &&
            (route.StartsWith("cart/items/") || route.StartsWith("wishlist/items/")))
        {
            operation.Summary = "Transfer a line between cart and wishlist";
            operation.Description = "Returns both updated snapshots. sourceRemoved reflects the native copy/move policy; false means the source remains. Replace both local snapshots.";
        }
        else if (route.StartsWith("cart/") && method != "GET" && route != "cart/guest" && route != "cart/merge")
        {
            operation.Description ??= "On success replace the local cart with the returned snapshot. Read warnings and checkout blockers. All displayed amounts are already in their declared working currency.";
        }
        else if (route.StartsWith("wishlist/items") && method != "GET")
        {
            operation.Description ??= "On success replace the local wishlist with the returned snapshot. Read warnings; prices are native selection prices in working currency.";
        }
        else if (route == "products/{id}/quote" && method == "POST")
        {
            operation.Description += " unitPrice and regularUnitPrice are per sellable unit; lineTotal and lineDiscountAmount refer to the selected quantity. All amounts use the current working currency; do not convert again.";
        }
        else if (route.Contains("/payments"))
        {
            operation.Description ??= "Payment attempt amount is the original gateway denomination identified by currencyCode, not the current working currency. Do not convert it before payment or reconciliation.";
        }
    }

    private static void DescribeCheckoutAndOrderContracts(OpenApiOperation operation, string route, string method)
    {
        if (route is "checkout/start" or "checkout/readiness" or "checkout/shipping-options" or "checkout/payment-methods")
        {
            operation.Deprecated = true;
            operation.Description = "Legacy browser preflight. Use the resumable checkout/sessions endpoints. This route remains available for existing clients.";
            return;
        }

        if (route == "checkout/sessions" || route == "checkout/sessions/current" || route == "checkout/sessions/{id}" && method == "GET")
        {
            operation.Summary = method == "POST" ? "Create or resume checkout" : "Read checkout session";
            operation.Description = "Use nextAction to choose the next step. Send the latest revision on every mutation. Optional delivery can be selected before payment; required delivery must be held first. canPrepareReview and canReadReview are eligibility hints, not a quote. If recovery is required, use confirmationSessionId and GET confirmation; 409 may contain sessionId. browserCheckout is the native fallback, not an API confirmation.";
        }
        else if (route == "checkout/sessions/{id}" && method == "DELETE")
        {
            operation.Summary = "Abandon current checkout";
            operation.Description = "Requires current revision. Releases only the provisional delivery hold; never abandons an unresolved durable placement or cancels an order. Returns 204.";
        }
        else if (route.StartsWith("checkout/sessions/") && route.EndsWith("/attributes"))
        {
            operation.Description = method == "GET"
                ? "Reads native zero-price, zero-weight list options before review. A paper invoice is configured in native checkout attributes. Use configurationRevision and revision from the response. Unsupported controls or rule-based options require browser checkout."
                : "Replace all supported choices before review, including the explicit yes/no invoice choice. Send both revisions and only returned attribute/value IDs. A changed selection clears shipping, payment and any delivery hold; retrieve the session and use its current revision. A stale configuration returns 409.";
        }
        else if (route.StartsWith("checkout/sessions/") && route.EndsWith("/review"))
        {
            operation.Summary = method == "POST" ? "Prepare native review" : "Read fresh checkout review";
            operation.Description = method == "POST"
                ? "Copies validated selections into native state; returns sessionId and new revision. Then use GET review in a separate request. If the response is lost, read current session; do not blindly repeat."
                : "Fresh quote in working currency. Confirm only with the returned revision, payableTotal, currencyCode and cartFingerprint, plus accepted terms. Does not place an order.";
        }
        else if (route.EndsWith("/confirm"))
        {
            operation.Summary = "Confirm checkout once";
            operation.Description = "Send a stable UUID Idempotency-Key and the accepted review. Reuse the same key and identical body only for recovery. A 200 result may be placed, rejected, or requiresReconciliation. Placement is not payment success. On timeout or ambiguity use GET confirmation, not a new order.";
        }
        else if (route.EndsWith("/confirmation"))
        {
            operation.Summary = "Recover checkout confirmation";
            operation.Description = "Read the owned durable attempt or order by session ID. pollConfirmation means do not start a new checkout; viewOrder means use orderId. Rejected permits restart after abandoning the current draft.";
        }
        else if (route.StartsWith("checkout/sessions/"))
        {
            operation.Description ??= "Use the current session ID and latest revision for writes. Refresh session on 409. A delivery hold is provisional until order placement; read expiresAtUtc and refresh slots if expired.";
        }
        else if (route == "orders" && method == "GET")
        {
            operation.Description ??= "Owned order history. Scheduled delivery window is nullable and in UTC with its time zone. Native status titles use working-language localization; use stable code for logic.";
        }
        else if (route.EndsWith("/returns") && method == "POST")
        {
            operation.Summary = "Create return requests";
            operation.Description = "Returns HTTP 201 with orderId, returnIds, created items and warnings. return_notification_failed means records were committed, not that submission failed. Do not resubmit solely for this warning.";
        }
        else if (route.EndsWith("/payments") && method == "POST")
        {
            operation.Summary = "Start payment for an existing order";
            operation.Description = "Use a stable UUID Idempotency-Key. Only the initial committed response can include handoff; GET opens its URL, POST submits its exact formFields. Never log or persist bank tokens. On timeout repeat the same key to recover the existing attempt; do not create a new key. Poll GET payment status and native order payment-status; awaiting_payment without handoff is not a new payment authorization. Gateway amount is in its original denomination.";
        }
        else if (route.StartsWith("payments/") || route.EndsWith("/payments"))
        {
            operation.Description = "Read owned payment attempts without bank verification or capture. No handoff replay. Follow nextAction; pollStatus is read-only and recoverStart requires the original key. reviewOrder is not authorization for a new attempt.";
        }
    }

    private static void ApplySecurity(OpenApiOperation operation, OperationFilterContext context)
    {
        operation.Security = new List<OpenApiSecurityRequirement>
        {
            Requirement("Bearer")
        };
        if (context.MethodInfo.IsDefined(typeof(PublicCatalogAttribute), true))
        {
            operation.Security.Add(new OpenApiSecurityRequirement());
            operation.Security.Add(Requirement("GuestCartToken"));
        }
        if (context.MethodInfo.IsDefined(typeof(AllowGuestCartAttribute), true))
            operation.Security.Add(Requirement("GuestCartToken"));
        if (context.MethodInfo.IsDefined(typeof(CreateGuestCartAttribute), true))
        {
            operation.Security.Clear();
            operation.Summary = "Create an anonymous cart";
            operation.Description = "Call once before adding the first item. Omit both credentials; store guestCartToken securely.";
            AddResponse(operation, "429", "Guest creation rate limit exceeded.");
        }
        if (context.MethodInfo.IsDefined(typeof(MergeGuestCartAttribute), true))
        {
            var both = Requirement("Bearer");
            foreach (var entry in Requirement("GuestCartToken")) both.Add(entry.Key, entry.Value);
            operation.Security = new List<OpenApiSecurityRequirement> { both };
            operation.Summary = "Merge the guest cart after login";
            operation.Description = "Send both tokens. Atomic transfer; retry safely with the same two tokens. A conflict preserves both carts.";
        }
    }

    private static void ApplyResponseMetadata(OpenApiOperation operation, string route, string section, string method, string tag)
    {
        AddResponse(operation, "400", "Invalid request or HTTPS requirement (ProblemDetails).");
        AddResponse(operation, "401", "Missing or invalid required customer identity / token (ProblemDetails).");
        AddResponse(operation, "403", "Native permission or account/store context denied (ProblemDetails).");
        AddResponse(operation, "503", "Store unavailable (ProblemDetails).");
        if ((section is "products" or "categories" or "brands") && route.StartsWith(section + "/{") ||
            section == "orders" && route != "orders" ||
            section == "cart" && route.StartsWith("cart/items/"))
            AddResponse(operation, "404", "Requested resource not found.");
        if (route == "products" && method == "GET")
            AddResponse(operation, "422", "Native price ranking candidate limit exceeded; narrow the filters.");
        if (section == "cart" && (method == "POST" || method == "PUT"))
            AddResponse(operation, "422", "Cart or coupon validation failed.");
        if (section is "cart" or "wishlist")
        {
            if (method is "PUT" or "POST") AddResponse(operation, "409", "Product or cart operation not supported in its current state.");
            if (method == "DELETE") AddResponse(operation, "404", "Item or applied gift card not found.");
            if (route == "cart/total") AddResponse(operation, "422", "Cart calculation unavailable.");
        }
        if (route == "cart/items" && method == "POST")
            AddResponse(operation, "409", "Product configuration is not supported by this API.");

        if (section is "wishlist" or "checkout" or "returns" or "shipments" or "recurring-payments" or "downloads" or "stock-subscriptions" || tag != null)
        {
            AddResponse(operation, "404", "Resource not found in the current customer/store scope.");
            AddResponse(operation, "422", "Native business validation failed.");
        }
        if (tag == "Feedback" && method == "POST")
            AddResponse(operation, "409", "Conversation is closed, request key conflicts or revision is stale.");
        if (section == "saved-lists")
        {
            AddResponse(operation, "404", "Owned list, selection or visible product not found.");
            if (method is "POST" or "PUT" or "DELETE") AddResponse(operation, "409", "Name already exists, list limit reached or concurrent change.");
            if (route.EndsWith("/items/{itemid}/cart")) AddResponse(operation, "422", "Native cart validation rejected the selection.");
        }
        if (section == "wishlist" && method == "POST") AddResponse(operation, "409", "Unsupported product configuration.");

        if (route.EndsWith("/confirm") && method == "POST" && section == "checkout")
        {
            var key = operation.Parameters?.FirstOrDefault(x => x.Name == "Idempotency-Key");
            if (key != null) key.Required = true;
        }
        if (route.StartsWith("checkout/sessions"))
            AddResponse(operation, "409", "Checkout expired, cart/address/rate changed, or stale draft revision.");
        if (tag == "Sharing") AddResponse(operation, "429", "Sharing rate limit exceeded.");
    }

    private static void NormalizeContract(OpenApiOperation operation, string route, string method)
    {
        if (operation.Parameters != null)
        {
            foreach (var parameter in operation.Parameters)
            {
                if (route == "notifications/preferences/{category}/{channel}" && parameter.In == ParameterLocation.Path)
                {
                    if (parameter.Name == "category")
                        parameter.Schema.Enum = [new OpenApiString("order_status")];
                    if (parameter.Name == "channel")
                        parameter.Schema.Enum = [new OpenApiString("in_app"), new OpenApiString("sms")];
                }

                if (parameter.In == ParameterLocation.Query)
                    parameter.Name = JsonNamingPolicy.CamelCase.ConvertName(parameter.Name);

                if (parameter.In == ParameterLocation.Query && parameter.Schema != null)
                {
                    switch (parameter.Name)
                    {
                        case "page":
                            parameter.Schema.Default = new OpenApiInteger(StorefrontLimits.DefaultPage);
                            parameter.Description ??= "One-based page number.";
                            break;
                        case "pageSize":
                            parameter.Schema.Default = new OpenApiInteger(StorefrontLimits.DefaultPageSize);
                            parameter.Description ??= "Number of items per page (1–100).";
                            break;
                        case "currencyCode" when route == "orders":
                            parameter.Description = "Historical customer currency. Required with minTotal, maxTotal or TotalAsc/TotalDesc sorting.";
                            break;
                        case "minTotal" or "maxTotal" when route == "orders":
                            parameter.Description = "Inclusive historical total in the specified currencyCode, never today's exchange rate.";
                            break;
                        case "status" when route == "me/feedbacks":
                            parameter.Schema.Enum = Enum.GetValues<BonakMarket.Core.Messaging.CustomerFeedbackStatus>()
                                .Select(x => (IOpenApiAny)new OpenApiInteger((int)x)).ToList();
                            break;
                        case "status" when route.EndsWith("/payments"):
                            parameter.Schema.Enum = new[] { "created", "initiating", "awaiting_payment", "verifying", "succeeded", "failed", "cancelled", "expired", "unknown" }.Select(x => (IOpenApiAny)new OpenApiString(x)).ToList();
                            break;
                        case "includePrice":
                            parameter.Schema.Default = new OpenApiBoolean(true);
                            break;
                        case "sort":
                            var sortType = SortType(route);
                            if (sortType != null)
                            {
                                var names = Enum.GetNames(sortType);
                                parameter.Schema = new OpenApiSchema
                                {
                                    Type = "string",
                                    Enum = names.Select(x => (IOpenApiAny)new OpenApiString(x)).ToList(),
                                    Default = new OpenApiString(names[0])
                                };
                            }
                            break;
                    }
                }

                if (method == "POST" && (route.EndsWith("/payments") || route.EndsWith("/confirm")) &&
                    string.Equals(parameter.Name, "Idempotency-Key", StringComparison.OrdinalIgnoreCase))
                {
                    parameter.Required = true;
                    parameter.Description = "A stable UUID for this payment attempt. Reuse the same key for recovery.";
                }
                if (method == "DELETE" && (route.EndsWith("/delivery-slot") || route == "checkout/sessions/{id}") && parameter.Name == "revision")
                    parameter.Required = true;
            }
        }

        // Retain genuine binary endpoints. DTO responses are JSON, not OData or XML.
        var binary = route.StartsWith("downloads/") && (route.EndsWith("/file") || route.EndsWith("/license"));
        if (binary)
        {
            // The native download may return any stored MIME type or redirect to HTTPS.
            if (operation.Responses.TryGetValue("200", out var response))
            {
                response.Description = "File stream; actual Content-Type is the stored file MIME type.";
                response.Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/octet-stream"] = new() { Schema = new OpenApiSchema { Type = "string", Format = "binary" } }
                };
            }
            AddResponse(operation, "302", "Redirect to the configured HTTPS download URL.");
            operation.Responses["302"].Headers["Location"] = new OpenApiHeader
            {
                Description = "HTTPS download URL.", Schema = new OpenApiSchema { Type = "string", Format = "uri" }
            };
        }
        else
        {
            foreach (var response in operation.Responses.Where(x => x.Key.StartsWith("2", StringComparison.Ordinal)))
            {
                var content = response.Value.Content;
                if (content == null || !content.TryGetValue("application/json", out var json))
                    continue;
                content.Clear();
                content.Add("application/json", json);
            }
        }

        // Bodyless success responses must not advertise a JSON payload.
        foreach (var response in operation.Responses.Where(x => x.Key is "204" or "202" or "302"))
            response.Value.Content?.Clear();

        // All currently documented body/form actions require an input object.
        if (operation.RequestBody != null)
        {
            operation.RequestBody.Required = true;
            var content = operation.RequestBody.Content;
            if (content != null && content.TryGetValue("application/json", out var json))
            {
                content.Clear();
                content.Add("application/json", json);
            }
            else if (content != null)
            {
                foreach (var form in content.Values)
                {
                    if (form.Schema?.Properties == null)
                        continue;
                    if (route == "products/{productid}/reviews")
                        form.Schema.Required.Add("rating");
                    foreach (var property in form.Schema.Properties.ToArray())
                    {
                        var name = JsonNamingPolicy.CamelCase.ConvertName(property.Key);
                        if (name == property.Key)
                            continue;
                        form.Schema.Properties.Remove(property.Key);
                        form.Schema.Properties.Add(name, property.Value);
                        if (form.Schema.Required.Remove(property.Key))
                            form.Schema.Required.Add(name);
                    }
                }
            }
        }
    }

    private static Type SortType(string route) => route switch
    {
        "products" => typeof(CatalogSort),
        "categories" or "brands" or "pages" => typeof(NameSort),
        "orders" => typeof(OrderSort),
        "returns" or "downloads" or "recurring-payments" or "stock-subscriptions" => typeof(DateSort),
        "reward-points" => typeof(RewardPointSort),
        _ when route.EndsWith("/reviews") => typeof(ReviewSort),
        _ when route.EndsWith("/payments") => typeof(DateSort),
        _ => null
    };

    private static void DescribeProblemResponses(OpenApiOperation operation)
    {
        foreach (var entry in operation.Responses)
        {
            if (!int.TryParse(entry.Key, out var status) || status < 400 || status >= 600) continue;
            entry.Value.Content ??= new Dictionary<string, OpenApiMediaType>();
            entry.Value.Content.Clear();
            entry.Value.Content["application/problem+json"] = new OpenApiMediaType
            {
                Schema = new OpenApiSchema
                {
                    Type = "object",
                    Required = new HashSet<string> { "status", "code", "title", "traceId" },
                    AdditionalPropertiesAllowed = true,
                    Properties = new Dictionary<string, OpenApiSchema>
                    {
                        ["status"] = new() { Type = "integer", Format = "int32" },
                        ["code"] = new() { Type = "string", Description = "Stable machine-readable error code." },
                        ["title"] = new() { Type = "string" },
                        ["detail"] = new() { Type = "string", Nullable = true },
                        ["traceId"] = new() { Type = "string" },
                        ["errors"] = new() { Type = "object", AdditionalProperties = new OpenApiSchema
                            { Type = "array", Items = new OpenApiSchema { Type = "string" } } },
                        ["warnings"] = new() { Type = "array", Items = new OpenApiSchema { Type = "string" } },
                        ["blockers"] = new() { Type = "array", Items = new OpenApiSchema { Type = "string" } },
                        ["sessionId"] = new() { Type = "string", Format = "uuid", Description = "Checkout session to recover when placement is unresolved." },
                        ["conflicts"] = new() { Type = "array", Items = new OpenApiSchema { Type = "object", Properties = new Dictionary<string, OpenApiSchema> { ["itemId"] = new() { Type = "integer" }, ["productId"] = new() { Type = "integer" }, ["code"] = new() { Type = "string" } } } }
                    }
                }
            };
        }
    }

    private static OpenApiSecurityRequirement Requirement(string scheme) => new()
    {
        [new OpenApiSecurityScheme { Reference = new OpenApiReference
            { Type = ReferenceType.SecurityScheme, Id = scheme } }] = Array.Empty<string>()
    };

    private static void AddResponse(OpenApiOperation operation, string code, string description)
    {
        if (operation.Responses.TryGetValue(code, out var existing))
            existing.Description = description;
        else
            operation.Responses.Add(code, new OpenApiResponse { Description = description });
    }

}
