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
    private const string Sms = "sms";

    internal static bool Supports(string category, string channel)
        => string.Equals(category, OrderStatus, StringComparison.Ordinal)
            && (string.Equals(channel, InApp, StringComparison.Ordinal) ||
                string.Equals(channel, Sms, StringComparison.Ordinal));

    public async Task<NotificationPreferenceDto> GetOrderStatusAsync(CancellationToken ct)
        => Map(await preferences.GetOrderStatusAsync(request.Customer, request.StoreId, ct), InApp);

    public async Task<NotificationPreferenceDto> SetOrderStatusAsync(bool enabled, CancellationToken ct)
        => Map(await preferences.SetOrderStatusAsync(request.Customer, request.StoreId, enabled, ct), InApp);

    /// <summary>Reads the current customer's transactional SMS preference.</summary>
    public async Task<NotificationPreferenceDto> GetOrderSmsAsync(CancellationToken ct)
        => Map(await preferences.GetOrderSmsAsync(request.Customer, request.StoreId, ct), Sms);

    /// <summary>Updates the current customer's transactional SMS preference.</summary>
    public async Task<NotificationPreferenceDto> SetOrderSmsAsync(bool enabled, CancellationToken ct)
        => Map(await preferences.SetOrderSmsAsync(request.Customer, request.StoreId, enabled, ct), Sms);

    private static NotificationPreferenceDto Map(CustomerNotificationPreference value, string channel)
        => value == null ? null : new(OrderStatus, channel, value.Enabled, value.AllowedByStorePolicy);
}
