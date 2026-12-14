using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Maps the native preference to the private storefront contract.</summary>
public sealed class CustomerNotificationPreferenceFacade(ICustomerNotificationPreferenceService preferences,
    StorefrontRequestContext request)
{
    private const string OrderStatus = "order_status";
    private const string InApp = "in_app";

    internal static bool Supports(string category, string channel)
        => string.Equals(category, OrderStatus, StringComparison.Ordinal)
            && string.Equals(channel, InApp, StringComparison.Ordinal);

    public async Task<NotificationPreferenceDto> GetOrderStatusAsync(CancellationToken ct)
        => Map(await preferences.GetOrderStatusAsync(request.Customer, request.StoreId, ct));

    public async Task<NotificationPreferenceDto> SetOrderStatusAsync(bool enabled, CancellationToken ct)
        => Map(await preferences.SetOrderStatusAsync(request.Customer, request.StoreId, enabled, ct));

    private static NotificationPreferenceDto Map(CustomerNotificationPreference value)
        => value == null ? null : new(OrderStatus, InApp, value.Enabled, value.AllowedByStorePolicy);
}
