using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BonakMarket.Core.Messaging;

internal sealed class CustomerNotificationMap : IEntityTypeConfiguration<CustomerNotification>
{
    public void Configure(EntityTypeBuilder<CustomerNotification> builder)
    {
        builder.ToTable("CustomerNotification");
        // Ownership is an immutable snapshot, checked against the live order and customer on access.
        // A single cascading order FK avoids multiple cascading paths through the customer.
        builder.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId)
            .HasConstraintName("FK_CustomerNotification_Order").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.OrderId, x.Kind }).IsUnique()
            .HasDatabaseName("UX_CustomerNotification_Order_Kind");
        // Source subscription is deliberately not a foreign key: it is consumed
        // atomically when the notification is created.
        builder.HasIndex(x => x.StockSubscriptionId).IsUnique()
            .HasDatabaseName("UX_CustomerNotification_StockSubscription");
        // Saved-list identity is a history snapshot, not a cascading foreign key.
        builder.HasIndex(x => new { x.ShoppingListObservationRevision, x.Kind }).IsUnique()
            .HasDatabaseName("UX_CustomerNotification_ListRevision_Kind");
        builder.HasIndex(x => new { x.CustomerId, x.StoreId, x.CreatedOnUtc, x.Id })
            .HasDatabaseName("IX_CustomerNotification_Owner_Created");
        builder.HasIndex(x => new { x.CustomerId, x.StoreId, x.ReadOnUtc })
            .HasDatabaseName("IX_CustomerNotification_Owner_Read");
    }
}
