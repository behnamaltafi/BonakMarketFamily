using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using BonakMarket.Core.Localization;

namespace BonakMarket.Identity.Filters;

/// <summary>Localizes customer-visible warnings without exposing unknown provider or exception text.</summary>
public sealed class CustomerApiWarningLocalizer(
    ILocalizationService localization, ILanguageService languages, ILogger<CustomerApiWarningLocalizer> logger)
{
    private static readonly Regex CodePattern = new("^[a-z][a-z0-9]*(?:_[a-z0-9]+)+$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex NumericValue = new(@"^[\p{Nd}.,،٬٫\s-]{1,128}$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Placeholder = new(@"\{(\d+)\}", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly (string Key, string Fallback)[] NativeResources =
    [
        ("ShoppingCart.IsDisabled", "cart_warning_review"),
        ("Wishlist.IsDisabled", "cart_warning_review"),
        ("ShoppingCart.Bundle.BundleItemUnpublished", "cart_bundle_invalid"),
        ("ShoppingCart.Bundle.MissingProduct", "cart_bundle_invalid"),
        ("ShoppingCart.Bundle.Quantity", "cart_bundle_invalid"),
        ("ShoppingCart.Bundle.ProductResrictions", "cart_bundle_invalid"),
        ("ShoppingCart.CannotLoadProduct", "cart_product_invalid"),
        ("ShoppingCart.CannotMixStandardAndAutoshipProducts", "cart_warning_review"),
        ("ShoppingCart.MaximumShoppingCartItems", "cart_warning_review"),
        ("ShoppingCart.MaximumWishlistItems", "cart_warning_review"),
        ("ShoppingCart.RecipientNameError", "cart_required_attribute"),
        ("ShoppingCart.SenderNameError", "cart_required_attribute"),
        ("ShoppingCart.RecipientEmailError", "invalid_email"),
        ("ShoppingCart.SenderEmailError", "invalid_email"),
        ("Products.NotFound", "product_not_found"),
        ("ShoppingCart.ProductDeleted", "product_unavailable"),
        ("ShoppingCart.ProductNotAvailableForOrder", "product_unavailable"),
        ("ShoppingCart.Bundle.NoCustomerEnteredPrice", "cart_price_range"),
        ("ShoppingCart.BuyingDisabled", "product_unavailable"),
        ("ShoppingCart.WishlistDisabled", "product_unavailable"),
        ("Products.CallForPrice", "cart_product_invalid"),
        ("ShoppingCart.CustomerEnteredPrice.RangeError", "cart_price_range"),
        ("ShoppingCart.QuantityShouldPositive", "invalid_quantity"),
        ("ShoppingCart.MinimumQuantity", "cart_quantity_invalid"),
        ("ShoppingCart.MaximumQuantity", "cart_quantity_invalid"),
        ("ShoppingCart.AllowedQuantities", "cart_quantity_invalid"),
        ("ShoppingCart.QuantityExceedsStock", "cart_quantity_invalid"),
        ("ShoppingCart.OutOfStock", "product_unavailable"),
        ("ShoppingCart.NotAvailable", "product_unavailable"),
        ("ShoppingCart.ProductUnpublished", "product_unavailable"),
        ("ShoppingCart.AttributeError", "cart_required_attribute"),
        ("ShoppingCart.NotAvailableVariant", "invalid_variants"),
        ("ShoppingCart.ProductLinkageAttributeWarning", "cart_required_attribute"),
        ("ShoppingCart.ProductLinkageProductNotLoading", "cart_product_invalid"),
        ("ShoppingCart.RequiredProductWarning", "cart_required_product"),
        ("ShoppingCart.SyncedRequiredProductQuantityWarning", "cart_quantity_invalid"),
        ("ShoppingCart.EnterAttributeValue", "cart_required_attribute"),
        ("ShoppingCart.UploadAttributeFile", "cart_required_attribute"),
        ("ShoppingCart.SelectAttribute", "cart_required_attribute"),
        ("Customer.DoesNotExist", "account_ineligible"),
        ("Checkout.AnonymousNotAllowed", "authentication_required"),
        ("ShoppingCart.CartIsEmpty", "cart_empty"),
        ("Checkout.EsdRevocationWaiverConfirmation.PleaseAgree", "agreement_required"),
        ("Checkout.MinOrderSubtotalAmount", "cart_subtotal_limit"),
        ("Checkout.MaxOrderSubtotalAmount", "cart_subtotal_limit"),
        ("Checkout.DeliverySlotRequired", "delivery_slot_required"),
        ("Checkout.DeliverySlotUnavailable", "delivery_slot_unavailable"),
        ("Checkout.ShippingOptionCouldNotBeLoaded", "shipping_unavailable"),
        ("Admin.System.Warnings.NoShipmentItems", "shipping_no_items"),
        ("Order.CannotCalculateShippingTotal", "shipping_unavailable"),
        ("Order.CannotCalculateOrderTotal", "checkout_total_unavailable"),
        ("Order.BillingAddressMissing", "checkout_addresses_required"),
        ("Order.ShippingAddressMissing", "checkout_addresses_required"),
        ("Order.CountryNotAllowedForBilling", "cart_address_country_invalid"),
        ("Order.CountryNotAllowedForShipping", "cart_address_country_invalid"),
        ("Common.Error.InvalidEmail", "invalid_email"),
        ("Payment.MethodNotAvailable", "payment_method_unavailable"),
        ("Payment.RecurringPaymentNotSupported", "payment_method_unavailable"),
        ("Payment.RecurringPaymentTypeUnknown", "payment_method_unavailable"),
        ("Order.NoRecurringProducts", "cart_warning_review"),
        ("Order.InitialOrderDoesNotExistForRecurringPayment", "order_not_found")
    ];

    private IReadOnlyList<(string Key, string Source, string Persian, string Fallback)> _templates;

    /// <summary>Returns a safe Persian display message for a stable error code.</summary>
    public static string CodeMessage(string code) => CustomerApiErrorLocalization.Message(code);

    /// <summary>Preserves the original machine codes while localizing all human-readable warnings.</summary>
    public (IReadOnlyList<string> Warnings, IReadOnlyList<string> Messages) Translate(IEnumerable<string> warnings)
        => TranslateCore(warnings, TranslateNative);

    internal static (IReadOnlyList<string> Warnings, IReadOnlyList<string> Messages) TranslateWithoutNative(IEnumerable<string> warnings)
        => TranslateCore(warnings, NativeFallback);

    private static (IReadOnlyList<string> Warnings, IReadOnlyList<string> Messages) TranslateCore(
        IEnumerable<string> warnings, Func<string, string> translateNative)
    {
        var values = new List<string>();
        var messages = new List<string>();
        foreach (var warning in warnings ?? Array.Empty<string>())
        {
            var isCode = IsCode(warning);
            var message = isCode ? CodeMessage(warning) : translateNative(warning);
            values.Add(isCode ? warning : message);
            messages.Add(message);
        }

        return (values.ToArray(), messages.ToArray());
    }

    private static bool IsCode(string value)
        => !string.IsNullOrEmpty(value) && (CustomerApiErrorLocalization.IsKnownCode(value) ||
            value.Length <= 100 && CodePattern.IsMatch(value));

    private string TranslateNative(string value)
    {
        // Existing native order validation contains these three unlocalized messages.
        var code = value switch
        {
            "Complete your profile and select an active guild before purchasing." => "profile_guild_required",
            "A valid Iranian billing address is required." => "invalid_billing_address",
            "A valid Iranian shipping address is required." => "invalid_shipping_address",
            _ => null
        };
        if (code != null)
            return CodeMessage(code);

        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048)
            return CodeMessage("cart_warning_review");

        foreach (var template in _templates ??= LoadTemplates())
        {
            if (value == template.Key)
                return FormatPersian(template.Persian, [], template.Fallback);

            if (TryMatch(template.Source, value, out var arguments))
                return FormatPersian(template.Persian, arguments, template.Fallback);
        }

        return NativeFallback(value);
    }

    private static string NativeFallback(string value)
    {
        foreach (var (key, fallback) in NativeResources)
        {
            if (string.Equals(value, key, StringComparison.Ordinal))
                return CodeMessage(fallback);
        }

        return CodeMessage("cart_warning_review");
    }

    private IReadOnlyList<(string Key, string Source, string Persian, string Fallback)> LoadTemplates()
    {
        var templates = new List<(string, string, string, string)>();
        try
        {
            var installed = languages.GetAllLanguages(includeHidden: true);
            var persian = installed.FirstOrDefault(x => x.LanguageCulture?.StartsWith("fa", StringComparison.OrdinalIgnoreCase) == true);
            var english = installed.FirstOrDefault(x => x.LanguageCulture?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true);
            foreach (var (key, fallback) in NativeResources)
            {
                string fa = persian == null ? null : localization.GetResource(key, persian.Id, false, returnEmptyIfNotFound: true);
                string en = english == null ? null : localization.GetResource(key, english.Id, false, returnEmptyIfNotFound: true);
                if (!string.IsNullOrEmpty(fa))
                    templates.Add((key, fa, fa, fallback));
                if (!string.IsNullOrEmpty(en) && en != fa)
                    templates.Add((key, en, fa, fallback));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A missing locale or unavailable database must not change the original HTTP outcome.
            logger.LogWarning("Native customer warning localization unavailable: {ErrorType}", ex.GetType().Name);
        }

        return templates;
    }

    private static bool TryMatch(string template, string value, out object[] arguments)
    {
        arguments = [];
        var placeholders = Placeholder.Matches(template);
        if (placeholders.Count == 0)
            return string.Equals(template, value, StringComparison.Ordinal);

        // Only native numbered placeholders are interpreted. Unknown or free-form
        // dynamic values are never copied into the response.
        if (placeholders.Count > 8 || template.Length > 2048)
            return false;

        var indexes = new int[placeholders.Count];
        for (int i = 0; i < placeholders.Count; i++)
        {
            if (!int.TryParse(placeholders[i].Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out indexes[i]) ||
                indexes[i] > 7)
                return false;
        }

        var pattern = new System.Text.StringBuilder("^");
        var offset = 0;
        foreach (Match placeholder in placeholders)
        {
            pattern.Append(Regex.Escape(template[offset..placeholder.Index]));
            pattern.Append("(.+?)");
            offset = placeholder.Index + placeholder.Length;
        }
        pattern.Append(Regex.Escape(template[offset..])).Append('$');
        Match match;
        try
        {
            match = Regex.Match(value, pattern.ToString(), RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(20));
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        if (!match.Success)
            return false;

        arguments = new object[indexes.Max() + 1];
        for (int i = 0; i < indexes.Length; i++)
            arguments[indexes[i]] = match.Groups[i + 1].Value;
        return true;
    }

    private static string FormatPersian(string template, object[] arguments, string fallback)
    {
        if (string.IsNullOrEmpty(template) || !Regex.IsMatch(template, @"[\u0600-\u06FF]") ||
            template.Contains('<') || template.Contains('>') ||
            arguments.Any(x => x is not string text || !NumericValue.IsMatch(text)))
            return CodeMessage(fallback);

        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, arguments);
        }
        catch (FormatException)
        {
            return CodeMessage(fallback);
        }
    }
}
