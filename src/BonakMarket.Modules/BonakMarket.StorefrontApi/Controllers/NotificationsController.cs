using Microsoft.AspNetCore.Mvc;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Controllers;

/// <summary>Private in-app order notifications, independent of email and SMS delivery.</summary>
[Route("api/storefront/v1/notifications")]
[StorefrontPermission(StorefrontPermissions.Notifications)]
[StorefrontPermission(StorefrontPermissions.Orders)]
public sealed class NotificationsController(CustomerNotificationFacade notifications) : StorefrontController
{
    /// <summary>Lists owned notifications with an optional read-state filter.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PageDto<CustomerNotificationDto>), 200)]
    public async Task<ActionResult<PageDto<CustomerNotificationDto>>> List([FromQuery] NotificationSearchRequest filter, CancellationToken ct) =>
        Ok(await notifications.ListAsync(filter, ct));

    /// <summary>Counts unread notifications in the current customer and store scope.</summary>
    [HttpGet("unread-count")]
    [ProducesResponseType(typeof(NotificationUnreadCountDto), 200)]
    public async Task<ActionResult<NotificationUnreadCountDto>> UnreadCount(CancellationToken ct) =>
        Ok(await notifications.UnreadCountAsync(ct));

    /// <summary>Marks an owned notification read. Repeated calls preserve its first-read timestamp.</summary>
    [HttpPut("{id:int}/read")]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    public async Task<IActionResult> MarkRead(int id, CancellationToken ct)
    {
        if (!await notifications.MarkReadAsync(id, ct))
        {
            return Error(404, "notification_not_found");
        }

        return NoContent();
    }

    /// <summary>Marks currently visible unread notifications read without accepting client ownership data.</summary>
    [HttpPut("read-all")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        await notifications.MarkAllReadAsync(ct);
        return NoContent();
    }
}
