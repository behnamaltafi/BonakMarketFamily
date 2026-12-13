using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Any;
using Swashbuckle.AspNetCore.SwaggerGen;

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

            var state = nullability.Create(property).ReadState;
            if (state != NullabilityState.Unknown && value.Reference == null)
                value.Nullable = state == NullabilityState.Nullable;

            var ignore = property.GetCustomAttribute<JsonIgnoreAttribute>();
            if (responseDto && state == NullabilityState.NotNull &&
                (ignore == null || ignore.Condition == JsonIgnoreCondition.Never))
                schema.Required.Add(name);

            if (name == "warningMessages")
                value.Description = "Persian display messages in the same order as warnings. Use these for display; warnings may retain stable machine codes.";
            else if (name == "blockerMessages")
                value.Description = "Persian display messages in the same order as the stable blocker codes.";
            else if (name == "message" && type.Name is ("ProductQuoteDto" or "SavedListCopyLineDto" or "GuestCartConflictDto" or "StorefrontPaymentDto"))
                value.Description = "Persian display message for the stable code.";

            DescribeMonetaryField(type.Name, name, value);
            // Publish existing wire values; do not rename states or change domain enums.
            switch (type.Name, name)
            {
                case ("CustomerNotificationDto", "type"):
                    SetValues(value, "order_placed", "payment_confirmed", "order_shipped", "order_delivered", "order_cancelled", "unknown");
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
                    "CartTotalDto" or "CartGiftCardDto" or "CheckoutShippingOptionDto" or "CheckoutReviewDto" or "CatalogPriceRangeDto" =>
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
