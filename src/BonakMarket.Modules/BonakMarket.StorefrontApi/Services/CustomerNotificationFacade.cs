using BonakMarket.Core.Localization;
using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Maps the native notification lifecycle to the storefront contract.</summary>
public sealed class CustomerNotificationFacade(ICustomerNotificationService notifications,
    StorefrontRequestContext request, ILocalizationService localization)
{
    /// <summary>Returns the customer's paged notification history in the current store.</summary>
    public Task<PageDto<CustomerNotificationDto>> ListAsync(NotificationSearchRequest filter, CancellationToken ct) =>
        notifications.Query(request.Customer, request.StoreId, filter.IsRead)
            .PageAsync(filter, rows => Task.FromResult(rows.Select(Map).ToList()), ct);

    /// <summary>Returns the visible unread count.</summary>
    public async Task<NotificationUnreadCountDto> UnreadCountAsync(CancellationToken ct) =>
        new(await notifications.UnreadCountAsync(request.Customer, request.StoreId, ct));

    /// <summary>Acknowledges an owned notification, preserving the original read time on replay.</summary>
    public Task<bool> MarkReadAsync(int id, CancellationToken ct) =>
        notifications.MarkReadAsync(request.Customer, request.StoreId, id, ct);

    /// <summary>Acknowledges all currently visible unread notifications.</summary>
    public Task MarkAllReadAsync(CancellationToken ct) =>
        notifications.MarkAllReadAsync(request.Customer, request.StoreId, ct);

    private CustomerNotificationDto Map(CustomerNotification notification)
    {
        string code = NotificationKindMapping.Code(notification.Kind);
        string key = "Plugins.StorefrontApi.Notifications." + code;
        return new(notification.Id, code, localization.GetResource(key + ".Title"),
            localization.GetResource(key + ".Message"), notification.CreatedOnUtc,
            notification.ReadOnUtc, notification.OrderId) {
            ProductId = notification.ProductId,
            ShoppingListId = notification.ShoppingListId,
            ShoppingListItemId = notification.ShoppingListItemId
        };
    }
}
