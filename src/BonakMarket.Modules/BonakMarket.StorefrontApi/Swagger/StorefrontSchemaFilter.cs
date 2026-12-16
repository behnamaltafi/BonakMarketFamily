using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Any;
using Swashbuckle.AspNetCore.SwaggerGen;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Swagger;

/// <summary>Matches Storefront DTO schemas to the scoped web JSON formatter.</summary>
internal sealed class StorefrontSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        var type = context.Type;
        if (type.Namespace is not ("BonakMarket.StorefrontApi.Models" or "BonakMarket.PaymentGateway.Models") ||
            schema.Properties == null || schema.Properties.Count == 0)
            return;

        if (type == typeof(UpdateCartItem))
        {
            // UpdateCartItem.Validate accepts either value or both, including active=false.
            schema.AnyOf =
            [
                new OpenApiSchema
                {
                    Required = new HashSet<string> { "quantity" },
                    Properties = new Dictionary<string, OpenApiSchema> { ["quantity"] = new() { Type = "integer" } }
                },
                new OpenApiSchema
                {
                    Required = new HashSet<string> { "active" },
                    Properties = new Dictionary<string, OpenApiSchema> { ["active"] = new() { Type = "boolean" } }
                }
            ];
        }

        var nullability = new NullabilityInfoContext();
        var responseDto = type.Name.Contains("Dto", StringComparison.Ordinal);
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ??
                JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            var original = schema.Properties.Keys.FirstOrDefault(x =>
                string.Equals(x, property.Name, StringComparison.OrdinalIgnoreCase) || x == name);
            if (original == null)
                continue;

            var value = schema.Properties[original];
            if (original != name)
            {
                schema.Properties.Remove(original);
                schema.Properties[name] = value;
                if (schema.Required.Remove(original))
                    schema.Required.Add(name);
            }

            ApplyValidation(schema, type, property, name, value, nullability.Create(property).ReadState, responseDto);
            DescribeMonetaryField(type.Name, name, value);
            // Publish existing wire values; do not rename states or change domain enums.
            switch (type.Name, name)
            {
                case (nameof(OrderStatusDto), "code"):
                    SetValues(value, Enum.GetValues<OrderStatus>().Select(x => OrderStatusMapping.Order((int)x).Code)
                        .Concat(Enum.GetValues<PaymentStatus>().Select(x => OrderStatusMapping.Payment((int)x).Code))
                        .Concat(Enum.GetValues<ShippingStatus>().Select(x => OrderStatusMapping.Shipping((int)x).Code))
                        .Concat(Enum.GetValues<ReturnCaseStatus>().Select(x => OrderStatusMapping.Return((int)x).Code))
                        .Append("unknown").Distinct().ToArray());
                    break;
                case (nameof(CustomerNotificationDto), "type"):
                    SetValues(value, Enum.GetValues<CustomerNotificationKind>().Select(NotificationKindMapping.Code)
                        .Append("unknown").Distinct().ToArray());
                    break;
                case (nameof(CustomerNotificationDto), "productId" or "shoppingListId" or "shoppingListItemId"):
                    // Conditional DTO members are omitted when absent, not serialized as null.
                    schema.Required.Remove(name);
                    value.Nullable = false;
                    break;
                case (nameof(ConfirmCheckoutRequest), "expectedOrderTotal"):
                    value.Minimum = 0;
                    break;
                case (nameof(ConfirmCheckoutRequest), "acceptTerms"):
                    schema.Required.Add(name);
                    value.Enum = [new OpenApiBoolean(true)];
                    value.Description = "Confirmation requires explicit acceptance of the terms.";
                    break;
                case (nameof(FeedbackCreateRequest) or nameof(FeedbackSummaryDto), "type"):
                    value.Enum = Enum.GetValues<CustomerFeedbackType>().Select(x => (IOpenApiAny)new OpenApiInteger((int)x)).ToList();
                    break;
                case (nameof(FeedbackSummaryDto), "status"):
                    value.Enum = Enum.GetValues<CustomerFeedbackStatus>().Select(x => (IOpenApiAny)new OpenApiInteger((int)x)).ToList();
                    break;
                case (nameof(StockSubscriptionChannelRequest) or nameof(StockSubscriptionChannelDto), "channel"):
                    SetValues(value, "email", "in_app", "sms");
                    break;
                case (nameof(StockNotificationChannelStateDto), "availableChannels"):
                    SetValues(value.Items, "email", "in_app", "sms");
                    break;
                case (nameof(NotificationPreferenceDto), "category"):
                    SetValues(value, "order_status");
                    break;
                case (nameof(NotificationPreferenceDto), "channel"):
                    SetValues(value, "in_app", "sms");
                    break;
                case ("CheckoutSessionDto", "nextAction"):
                    SetValues(value, "restart", "addresses", "shippingMethod", "deliverySlot", "paymentMethod",
                        "prepareReview", "readReview", "browserCheckout", "recoverConfirmation");
                    break;
                case ("CheckoutConfirmationDto", "nextAction"):
                    SetValues(value, "pollConfirmation", "viewOrder", "restartCheckout");
                    break;
                case ("StorefrontPaymentDto", "nextAction"):
                    SetValues(value, "viewOrder", "openHandoff", "pollStatus", "recoverStart", "reviewOrder");
                    break;
                case ("CheckoutSessionDto", "status"):
                    SetValues(value, "expired", "stale", "inProgress", "reviewPrepared", "readyForReview");
                    break;
                case ("CheckoutSessionDto", "currentStep"):
                    SetValues(value, "restart", "addresses", "shippingMethod", "deliverySlot", "paymentMethod", "review");
                    break;
                case ("CheckoutSessionDto", "completedSteps") when value.Items != null:
                    SetValues(value.Items, "addresses", "shippingMethod", "deliverySlot", "paymentMethod");
                    break;
                case ("CheckoutConfirmationDto", "status"):
                    SetValues(value, "placed", "rejected", "requiresReconciliation");
                    break;
                case ("ProductDto", "availability"):
                case ("ProductDetailDto", "availability"):
                    SetValues(value, "available", "out_of_stock", "unavailable");
                    break;
                case ("CartLineDto", "availability"):
                    SetValues(value, "available", "price_on_request", "validation_failed", "unavailable");
                    break;
                case ("SavedListCopyResultDto", "status"):
                    SetValues(value, "empty", "completed", "partial", "rejected");
                    break;
                case ("SavedListCopyLineDto", "status"):
                    SetValues(value, "added", "rejected", "not_attempted");
                    break;
                case ("CartStateDto", "cartType"):
                    SetValues(value, "guest", "customer");
                    break;
                case ("StorefrontPaymentDto", "status"):
                    SetValues(value, "created", "initiating", "awaiting_payment", "verifying", "succeeded", "failed", "cancelled", "expired", "unknown");
                    break;
                case ("StorefrontPaymentDto", "applicationStatus"):
                    SetValues(value, "not_applied", "applied", "requires_review", "unknown");
                    break;
                case ("StorefrontPaymentHandoffDto", "method"):
                    SetValues(value, "GET", "POST");
                    break;
            }
        }
    }

    private static void ApplyValidation(OpenApiSchema schema, Type type, PropertyInfo property, string name,
        OpenApiSchema value, NullabilityState state, bool responseDto)
    {
        // Legacy projections predate nullable annotations. MapAddress can return null.
        if (state == NullabilityState.Unknown)
        {
            state = (type.Name, name) switch
            {
                (nameof(OrderDetailDto), "billingAddress" or "shippingAddress") => NullabilityState.Nullable,
                (nameof(OrderDetailDto), "order" or "items" or "shipments" or "financials" or "allowedActions") or
                (nameof(OrderDto), "orderStatus" or "paymentStatus" or "shippingStatus" or "previewProducts") or
                (nameof(RewardPointsDto), "history") or
                (nameof(DownloadDetailsDto), "item" or "versions") or
                (nameof(CheckoutReadinessDto), "blockers") or
                (nameof(ReturnOptionsDto), "reasons" or "actions" or "items") or
                (nameof(ShipmentDetailDto), "shipment" or "items") => NullabilityState.NotNull,
                _ => state
            };
        }

        if (!responseDto && property.IsDefined(typeof(RequiredAttribute)))
        {
            schema.Required.Add(name);
            value.Nullable = false;
        }
        else if (state == NullabilityState.Nullable && value.Reference != null)
        {
            // In OpenAPI 3.0 a sibling of $ref is ignored. Admit only the referenced object or null.
            schema.Properties[name] = new OpenApiSchema
            {
                OneOf = [value, new OpenApiSchema { Type = "object", Nullable = true, Enum = [new OpenApiNull()] }]
            };
        }
        else if (state != NullabilityState.Unknown && value.Reference == null)
        {
            value.Nullable = state == NullabilityState.Nullable;
        }

        // Omitted non-nullable integers bind to zero unless the DTO supplies a default.
        if (!responseDto && property.PropertyType == typeof(int) && value.Minimum > 0)
        {
            if (name == "quantity" && (type == typeof(AddCartItem) || type == typeof(ProductQuoteRequest)))
                value.Default = new OpenApiInteger(1);
            else
                schema.Required.Add(name);
        }

        var ignore = property.GetCustomAttribute<JsonIgnoreAttribute>();
        if (responseDto && state == NullabilityState.NotNull &&
            (ignore == null || ignore.Condition == JsonIgnoreCondition.Never))
            schema.Required.Add(name);
    }

    private static void DescribeMonetaryField(string dto, string name, OpenApiSchema schema)
    {
        if (name == "currencyCode")
        {
            schema.Description ??= dto switch
            {
                "OrderDto" or "OrderLineDto" or "OrderFinancialsDto" or "OrderPaymentStatusDto" =>
                    "Historical order currency. Do not apply the current exchange rate.",
                "StorefrontPaymentDto" =>
                    "Original gateway attempt denomination; not a display amount.",
                "RewardPointDto" =>
                    "Historical order currency for linked entries; working currency for unlinked entries.",
                "PriceDto" or "CartLinePricingDto" or "ProductQuotePricingDto" or "CartSummaryDto" or
                    "CartTotalDto" or "CartGiftCardDto" or "CheckoutShippingOptionDto" or "CheckoutReviewDto" or "CatalogPriceRangeDto" or
                    "FreeShippingProgressDto" =>
                    "Current working currency. Amounts are already converted by the server.",
                _ => null
            };
        }

        if (dto == "PriceDto")
        {
            schema.Description ??= name switch
            {
                "unitPrice" or "finalPrice" => "Indicative final amount per sellable unit at pricingQuantity.",
                "regularUnitPrice" or "regularPrice" => "Regular amount per sellable unit if supplied by native pricing.",
                "unitDiscountAmount" or "discountAmount" => "Native discount per unit, distinct from retail saving.",
                _ => null
            };
        }
        else if (dto is "CartLinePricingDto" or "ProductQuotePricingDto")
        {
            schema.Description ??= name switch
            {
                "unitPrice" => "Final amount per sellable unit for this selection.",
                "lineTotal" => "Native total for the selected quantity.",
                "lineDiscountAmount" or "discountAmount" => "Native discount for the complete selected line.",
                _ => null
            };
        }
        else if (dto == "CartSummaryDto")
        {
            schema.Description ??= name switch
            {
                "estimatedTotal" => "Nonbinding cart estimate, not the final checkout review amount.",
                "payableTotal" => "Null for cart snapshots; obtain the authoritative amount from checkout review.",
                _ => null
            };
        }
    }

    private static void SetValues(OpenApiSchema schema, params string[] values)
    {
        schema.Enum = values.Select(x => (IOpenApiAny)new OpenApiString(x)).ToList();
    }
}
