#nullable enable

using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Data;

namespace BonakMarket.Core.Messaging;

/// <summary>Optional durable order SMS bridge. Implementations must stage in the supplied context without saving or sending.</summary>
public interface IOrderSmsNotificationStager
{
    /// <summary>Stages an eligible order milestone in the caller's native unit of work.</summary>
    void Stage(SmartDbContext db, Order order, CustomerNotificationKind kind, bool paidAtPlacement);
}
