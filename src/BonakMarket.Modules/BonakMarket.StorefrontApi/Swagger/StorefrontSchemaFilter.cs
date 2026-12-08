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

            // Publish existing wire values; do not rename states or change domain enums.
            switch (type.Name, name)
            {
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

    private static void SetValues(OpenApiSchema schema, params string[] values)
    {
        schema.Enum = values.Select(x => (IOpenApiAny)new OpenApiString(x)).ToList();
    }
}
