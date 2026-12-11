#nullable enable
using BonakMarket.Core.Checkout.Cart;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Checkout.Shipping;
using BonakMarket.Core.Common;
using BonakMarket.Core.Identity;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

public sealed class CheckoutOptions(StorefrontRequestContext request, CheckoutAddressChecks addressChecks,
    IShippingService shipping, IPaymentService payments)
{

    // Compare the selected shipping identity and exact native rate, not its display metadata.
    internal static bool MatchesSelectedShipping(CheckoutShippingOptionDto selected, int id, string? provider, decimal rate)
        => selected.Id == id && selected.Rate == rate &&
            string.Equals(selected.Provider, provider, StringComparison.OrdinalIgnoreCase);

    internal async Task<List<CheckoutShippingOptionDto>?> QuoteShipping(ShoppingCart cart, int addressId, CancellationToken ct)
    {
        var address = await addressChecks.OwnedAddress(addressId, ct);
        if (address == null || !await addressChecks.ValidAddress(address, true)) return null;
        var quote = await shipping.CreateShippingOptionRequestAsync(cart, address, request.StoreId);
        var result = await shipping.GetShippingOptionsAsync(quote);
        if (result.ShippingOptions.Count == 0) return null;
        return result.ShippingOptions.Select(x => new CheckoutShippingOptionDto(x.ShippingMethodId,
            x.ShippingRateComputationMethodSystemName, x.Name, x.Description, x.Rate)).ToList();
    }

    internal async Task<List<CheckoutPaymentOptionDto>> AvailablePaymentMethods(ShoppingCart cart)
    {
        if (!cart.Requirements.HasFlag(CheckoutRequirements.Payment)) return [];
        var methods = await payments.LoadActivePaymentProvidersAsync(cart, request.StoreId,
            PaymentMethodType.Standard | PaymentMethodType.Redirection, provideFallbackMethod: false);
        return methods.Where(x => x.Value.DisplayInPaymentMethodList &&
            (!cart.ContainsRecurringItem() || x.Value.RecurringPaymentType > RecurringPaymentType.NotSupported))
            .Select(x => new CheckoutPaymentOptionDto(x.Metadata.SystemName,
                x.Metadata.FriendlyName ?? x.Metadata.SystemName, x.Metadata.Description, x.Value.RequiresInteraction,
                x.Value.RequiresConfirmation, x.Value.RequiresPaymentSelection)).ToList();
    }
}
