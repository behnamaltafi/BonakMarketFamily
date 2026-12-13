using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BonakMarket.Identity.Filters;

/// <summary>Maps framework and known custom validation messages to the customer locale catalog.</summary>
internal static class CustomerApiValidationLocalization
{
    private static readonly IReadOnlyDictionary<string, string> KnownMessages = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Invalid category IDs."] = "invalid_category_ids",
        ["Invalid brand IDs."] = "invalid_brand_ids",
        ["Invalid specification option IDs."] = "invalid_specification_ids",
        ["Invalid price range."] = "invalid_price_range",
        ["Invalid sort."] = "invalid_sort",
        ["FromDateUtc must be earlier than ToDateUtc."] = "invalid_date_range",
        ["Invalid order total range."] = "invalid_order_total_range",
        ["Historical currency code is required for total filters or sorting."] = "historical_currency_required",
        ["A non-empty request body is required."] = "validation_body_required",
        ["A value is required."] = "required",
        ["The field is required."] = "required",
        ["The value is invalid."] = "invalid_value",
        ["The field must be a number."] = "validation_number",
        ["The field muss be a number."] = "validation_number",
        ["فیلد باید یک عدد باشد."] = "validation_number"
    };

    private static readonly (Regex Pattern, string Code)[] NumericRules =
    [
        (Rule(@"^The field .+ must be between (-?\d+(?:\.\d+)?) and (-?\d+(?:\.\d+)?)\.?$"), "validation_range"),
        (Rule(@"^The field .+ must be a string with a minimum length of (\d+) and a maximum length of (\d+)\.?$"), "validation_length_range"),
        (Rule(@"^The field .+ must be a string with a maximum length of (\d+)\.?$"), "validation_max_length"),
        (Rule(@"^The field .+ must be a string with a minimum length of (\d+)\.?$"), "validation_min_length"),
        (Rule(@"^The field .+ must be a string or array type with a maximum length of (\d+)\.?$"), "validation_max_items"),
        (Rule(@"^The field .+ must be a string or array type with a minimum length of (\d+)\.?$"), "validation_min_items")
    ];

    private static Regex Rule(string pattern) => new(pattern,
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(50));

    internal static string Translate(string message)
    {
        if (CustomerApiErrorLocalization.IsKnownCode(message))
            return Message(message);
        if (string.IsNullOrWhiteSpace(message))
            return Message("invalid_value");
        if (KnownMessages.TryGetValue(message, out var code))
            return Message(code);

        // Model binding errors may contain supplied values, JSON paths or runtime type names.
        // Match their category only, never interpolate any of those values.
        if (message.StartsWith("The JSON value could not be converted", StringComparison.Ordinal))
            return Message("validation_type");
        if (message.StartsWith("The input does not contain any JSON tokens", StringComparison.Ordinal) ||
            message.StartsWith("Unexpected end of JSON", StringComparison.Ordinal) ||
            message.Contains("is an invalid start of a value.", StringComparison.Ordinal) ||
            message.Contains("is invalid after a single JSON value.", StringComparison.Ordinal) ||
            message.StartsWith("The JSON object contains a trailing comma", StringComparison.Ordinal))
            return Message("validation_json");

        if (message.Length > 512)
            return Message("invalid_value");

        foreach (var (pattern, key) in NumericRules)
        {
            var match = pattern.Match(message);
            if (!match.Success)
                continue;
            var arguments = Enumerable.Range(1, match.Groups.Count - 1)
                .Select(i => (object)match.Groups[i].Value).ToArray();
            if (key == "validation_length_range" && Equals(arguments[0], arguments[1]))
                return string.Format(CultureInfo.InvariantCulture, Message("validation_exact_length"), arguments[0]);
            return string.Format(CultureInfo.InvariantCulture, Message(key), arguments);
        }

        if (message.StartsWith("The ", StringComparison.Ordinal) && message.EndsWith(" field is required.", StringComparison.Ordinal))
            return Message("required");
        if (message.StartsWith("The ", StringComparison.Ordinal) && message.EndsWith(" field is not a valid e-mail address.", StringComparison.Ordinal))
            return Message("invalid_email");
        if (message.StartsWith("The ", StringComparison.Ordinal) && message.EndsWith(" field is not a valid phone number.", StringComparison.Ordinal))
            return Message("validation_phone");
        if (message.StartsWith("The ", StringComparison.Ordinal) && message.EndsWith(" field is not a valid fully-qualified http, https, or ftp URL.", StringComparison.Ordinal))
            return Message("validation_url");
        if (message.StartsWith("The field ", StringComparison.Ordinal) && message.Contains(" is invalid.", StringComparison.Ordinal))
            return Message("validation_choice");
        if (message.StartsWith("The field ", StringComparison.Ordinal) && message.Contains(" must match the regular expression ", StringComparison.Ordinal))
            return Message(message.EndsWith("'^[0-9]{6}$'.", StringComparison.Ordinal) ? "invalid_otp_format" : "invalid_format");
        if (message.EndsWith(" must be a number.", StringComparison.Ordinal) ||
            message.EndsWith(" muss be a number.", StringComparison.Ordinal) ||
            message.EndsWith(" باید یک عدد باشد.", StringComparison.Ordinal))
            return Message("validation_number");
        if (message.StartsWith("The value ", StringComparison.Ordinal) &&
            (message.EndsWith(" is not valid.", StringComparison.Ordinal) ||
             message.Contains(" is not valid for ", StringComparison.Ordinal)))
            return Message("validation_type");
        if (message.StartsWith("The value ", StringComparison.Ordinal) && message.Contains(" is invalid.", StringComparison.Ordinal))
            return Message("validation_type");
        if (message.StartsWith("The value ", StringComparison.Ordinal) && message.Contains(" is not a valid date", StringComparison.Ordinal))
            return Message("validation_date");
        if (message.EndsWith(" do not match.", StringComparison.Ordinal))
            return Message("validation_compare");

        return Message("invalid_value");
    }

    // Only call for the original MVC binding/attribute errors before adding custom localized errors.
    internal static void LocalizeModelState(ModelStateDictionary modelState)
    {
        foreach (var entry in modelState.Values)
        {
            for (int i = 0; i < entry.Errors.Count; i++)
            {
                entry.Errors[i] = new ModelError(Translate(entry.Errors[i].ErrorMessage));
            }
        }
    }

    private static string Message(string code) => CustomerApiErrorLocalization.Message(code);
}
