using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using BonakMarket.Identity.CustomerApi;
using BonakMarket.Identity.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BonakMarket.Identity.Filters;

/// <summary>Projects existing validation results without changing ModelState or the legacy errors dictionary.</summary>
internal static class CustomerFieldErrors
{
    internal static void Add(ProblemDetails problem, HttpContext http, string code, bool persian)
    {
        var action = http.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        bool storefront = http.Request.Path.StartsWithSegments("/api/storefront/v1");
        if (problem is ValidationProblemDetails validation && validation.Errors.Count > 0)
        {
            var issues = new List<CustomerFieldError>();
            foreach (var (key, errors) in validation.Errors)
            {
                string field = FieldPath(key, action, storefront, out var property);
                foreach (string error in errors)
                {
                    string fieldCode = ValidationCode(key, error, property);
                    issues.Add(new(field, fieldCode, CustomerErrorMessages.Get(fieldCode, persian)));
                }
            }

            if (issues.Count > 0)
                problem.Extensions["fieldErrors"] = issues;
            return;
        }

        // Some domain checks return one business code instead of a ValidationProblemDetails.
        string target = code switch
        {
            "invalid_phone" => "Phone",
            "invalid_idempotency_key" => "Idempotency-Key",
            "invalid_code" or "otp_expired" => "Code",
            "checkout_attributes_invalid" => "choices",
            "invalid_return_items" or "return_quantity_exceeded" => "items",
            "gdpr_consent_required" => "gdprConsent",
            "invalid_shipping_address" => "addressId",
            "invalid_saved_list_name" or "saved_list_name_exists" => "name",
            "invalid_quantity" => "quantity",
            "invalid_variants" or "invalid_variant_attribute" or "multiple_variant_values" or "invalid_variant_value" => "variants",
            "stock_channel_invalid" or "stock_channel_unavailable" => "channel",
            "notification_preference_enabled_required" => "enabled",
            "coupon_not_applicable" or "gift_card_not_applicable" => "code",
            _ => null
        };
        if (target == null)
            return;

        // A saved selection can fail validation without any corresponding input on the current action.
        string fieldName = FieldPath(target, action, storefront, out _);
        if (fieldName != "$")
            problem.Extensions["fieldErrors"] = new[] { new CustomerFieldError(fieldName, code, CustomerErrorMessages.Get(code, persian)) };
    }

    private static string FieldPath(string key, ControllerActionDescriptor action, bool storefront, out PropertyInfo property)
    {
        property = null;
        if (string.IsNullOrEmpty(key) || key == "$")
            return "$";

        string path = key.StartsWith("$.", StringComparison.Ordinal) ? key[2..] : key;
        string[] parts = path.Split('.');
        if (action == null)
            return string.Join(".", storefront ? parts.Select(JsonNamingPolicy.CamelCase.ConvertName) : parts);

        foreach (var parameter in action.Parameters)
        {
            var source = parameter.BindingInfo?.BindingSource;
            if (source == BindingSource.Services || parameter.ParameterType == typeof(CancellationToken))
                continue;

            string bindingName = parameter.BindingInfo?.BinderModelName ?? parameter.Name;
            bool prefixed = parameter.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase) ||
                bindingName.Equals(parts[0], StringComparison.OrdinalIgnoreCase);
            if (prefixed && parts.Length == 1 && source != BindingSource.Body &&
                (parameter.ParameterType == typeof(string) || !parameter.ParameterType.IsClass))
                return bindingName;

            var segments = prefixed && parts.Length > 1 ? parts[1..] : parts;
            string field = ResolvePath(parameter.ParameterType, segments, storefront, out property);
            if (field != null)
                return field;
        }

        // Service-level keys such as "profile" and "location" are not fields on the wire.
        return "$";
    }

    private static string ResolvePath(Type type, string[] segments, bool storefront, out PropertyInfo property)
    {
        property = null;
        var names = new string[segments.Length];
        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            int bracket = segment.IndexOf('[');
            string member = bracket < 0 ? segment : segment[..bracket];
            var properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public);
            property = properties.FirstOrDefault(x => string.Equals(
                x.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name, member, StringComparison.OrdinalIgnoreCase))
                ?? type.GetProperty(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
            if (property == null)
                return null;

            names[i] = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ??
                (storefront ? JsonNamingPolicy.CamelCase.ConvertName(property.Name) : property.Name);
            type = property.PropertyType;
            if (bracket >= 0)
            {
                if (!segment.EndsWith(']') || !int.TryParse(segment.AsSpan(bracket + 1, segment.Length - bracket - 2), out int index) || index < 0)
                    return null;
                names[i] += $"[{index}]";
                type = type.GetElementType() ?? type.GenericTypeArguments.FirstOrDefault();
                if (type == null)
                    return null;
            }
        }

        return string.Join(".", names);
    }

    private static string ValidationCode(string key, string error, PropertyInfo property)
    {
        if (key == "$")
            return "invalid_json";
        if (key.StartsWith("$.", StringComparison.Ordinal))
            return "invalid_format";
        if (CustomerErrorMessages.IsKnown(error))
            return error;

        if (property != null)
        {
            // Match the native annotation's formatted error without revalidating the user's input.
            foreach (var rule in property.GetCustomAttributes<ValidationAttribute>())
            {
                if (rule.FormatErrorMessage(property.Name) != error)
                    continue;

                return rule switch
                {
                    RequiredAttribute => "required",
                    RangeAttribute => "out_of_range",
                    StringLengthAttribute or MaxLengthAttribute or MinLengthAttribute => "invalid_length",
                    EmailAddressAttribute => "invalid_email",
                    RegularExpressionAttribute => "invalid_format",
                    _ => "invalid_value"
                };
            }
        }

        // These are the existing IValidatableObject results. Do not copy arbitrary text to a display message.
        return error switch
        {
            "Invalid price range." => "invalid_price_range",
            "Invalid order total range." => "invalid_total_range",
            "FromDateUtc must be earlier than ToDateUtc." => "invalid_date_range",
            "Invalid category IDs." => "invalid_category_ids",
            "Invalid brand IDs." => "invalid_brand_ids",
            "Invalid specification option IDs." => "invalid_specification_option_ids",
            "Invalid sort." => "invalid_sort",
            "Historical currency code is required for total filters or sorting." => "required",
            "Quantity or active is required." => "cart_update_required",
            _ => "invalid_value"
        };
    }
}
