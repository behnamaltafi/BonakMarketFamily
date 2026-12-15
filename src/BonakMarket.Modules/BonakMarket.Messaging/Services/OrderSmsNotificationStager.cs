using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Data;
using BonakMarket.Core.Messaging;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// This runs before the order save completes. No settings write, separate context,
// external delivery, or database save. The logical delivery key is resolved
// after commit, so competing SMS intents cannot collide on the order save.
internal sealed class OrderSmsNotificationStager : IOrderSmsNotificationStager
{
    /// <inheritdoc/>
    public void Stage(SmartDbContext db, Order order, CustomerNotificationKind kind, bool paidAtPlacement)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
        {
            return;
        }

        var intent = new OrderSmsIntent(order.OrderGuid, order.CustomerId, order.StoreId,
            kind, paidAtPlacement, DateTime.UtcNow);
        if (!intent.IsValid)
        {
            return;
        }

        var envelope = intent.Envelope(false, Guid.NewGuid());
        if (db.ChangeTracker.Entries<OutboxMessage>().Any(x => x.State == EntityState.Added &&
            x.Entity.MessageType == OrderSmsIntent.IntentType && x.Entity.PartitionKey == envelope.PartitionKey))
        {
            return;
        }

        OutboxPublisher.Stage(db, envelope, MessageDestinations.Local);
    }
}
