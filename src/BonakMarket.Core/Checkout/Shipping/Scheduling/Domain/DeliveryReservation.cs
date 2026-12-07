using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Domain;
using BonakMarket.Core.Checkout.Orders;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Tracks a single delivery allocation for a checkout/order identity.</summary>
public class DeliveryReservation : BaseEntity
{
    /// <summary>Gets or sets the allocated slot identifier.</summary>
    public int DeliverySlotId { get; set; }

    /// <summary>Gets or sets the owning customer identifier.</summary>
    public int CustomerId { get; set; }

    /// <summary>Gets or sets the stable checkout/order identity.</summary>
    public Guid OrderGuid { get; set; }

    /// <summary>Gets or sets the committed order identifier.</summary>
    public int? OrderId { get; set; }

    /// <summary>Gets or sets the allocation state.</summary>
    public DeliveryReservationStatus Status { get; set; } = DeliveryReservationStatus.Held;

    /// <summary>Gets or sets the version used to reject stale allocation transitions.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Gets or sets the creation timestamp.</summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>Gets or sets the provisional expiration timestamp.</summary>
    public DateTime? ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets the last transition timestamp.</summary>
    public DateTime UpdatedOnUtc { get; set; }
}

internal class DeliveryReservationMap : IEntityTypeConfiguration<DeliveryReservation>
{
    public void Configure(EntityTypeBuilder<DeliveryReservation> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_DeliveryReservation_State", "Version > 0 AND ((Status = 1 AND OrderId IS NULL AND ExpiresAtUtc IS NOT NULL) OR (Status = 2 AND OrderId IS NOT NULL AND ExpiresAtUtc IS NULL) OR (Status = 3 AND ExpiresAtUtc IS NULL) OR (Status = 4 AND OrderId IS NULL AND ExpiresAtUtc IS NULL))");
        });
        builder.HasOne<DeliverySlot>().WithMany().HasForeignKey(x => x.DeliverySlotId).HasConstraintName("FK_DeliveryReservation_Slot").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).HasConstraintName("FK_DeliveryReservation_Order").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.DeliverySlotId).HasDatabaseName("IX_DeliveryReservation_DeliverySlotId");
        builder.HasIndex(x => x.OrderId).HasDatabaseName("IX_DeliveryReservation_OrderId");
        builder.HasIndex(x => x.OrderGuid).IsUnique().HasDatabaseName("UX_DeliveryReservation_OrderGuid");
        builder.HasIndex(x => new { x.Status, x.ExpiresAtUtc }).HasDatabaseName("IX_DeliveryReservation_Expiry");
    }
}
