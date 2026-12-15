using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Messaging;

/// <summary>A private, durable notification of an order or product milestone.</summary>
[Hookable(false)]
public sealed class CustomerNotification : BaseEntity
{
    /// <summary>Customer who owned the order or product subscription when the milestone was recorded.</summary>
    public int CustomerId { get; set; }
    /// <summary>Store in which the milestone was recorded.</summary>
    public int StoreId { get; set; }
    /// <summary>Native order identifier for order milestones; null for product notifications.</summary>
    public int? OrderId { get; set; }
    /// <summary>Native order associated with the notification.</summary>
    public Order Order { get; set; }
    /// <summary>Native product identifier for product notifications.</summary>
    public int? ProductId { get; set; }
    /// <summary>Consumed stock subscription identity, retained for one-shot deduplication.</summary>
    public int? StockSubscriptionId { get; set; }
    /// <summary>Saved list identity at generation time, retained even if the list is removed.</summary>
    public int? ShoppingListId { get; set; }
    /// <summary>Saved selection identity at generation time.</summary>
    public int? ShoppingListItemId { get; set; }
    /// <summary>Observation revision that generated this notification; combined with Kind for deduplication.</summary>
    public Guid? ShoppingListObservationRevision { get; set; }
    /// <summary>Immutable milestone type.</summary>
    public CustomerNotificationKind Kind { get; set; }
    /// <summary>UTC time at which the milestone was recorded.</summary>
    public DateTime CreatedOnUtc { get; set; }
    /// <summary>UTC time of first read, or null when unread.</summary>
    public DateTime? ReadOnUtc { get; set; }
}
