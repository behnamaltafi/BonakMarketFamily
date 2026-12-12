#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Filter private notifications using standard storefront paging.</summary>
public sealed class NotificationSearchRequest : PageRequest
{
    /// <summary>Omit for all notifications; false selects unread, true selects read.</summary>
    public bool? IsRead { get; set; }
}
