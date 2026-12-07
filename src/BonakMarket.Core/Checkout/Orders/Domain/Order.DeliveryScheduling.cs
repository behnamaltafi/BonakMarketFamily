using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Core.Checkout.Orders;

public partial class Order
{
    /// <summary>Gets or sets the booked delivery slot identifier.</summary>
    public int? DeliverySlotId { get; set; }

    /// <summary>Gets or sets the booked delivery start snapshot in UTC.</summary>
    public DateTime? ScheduledDeliveryStartUtc { get; set; }

    /// <summary>Gets or sets the booked delivery end snapshot in UTC.</summary>
    public DateTime? ScheduledDeliveryEndUtc { get; set; }

    /// <summary>Gets or sets the time zone used when the delivery window was accepted.</summary>
    public string ScheduledDeliveryTimeZoneId { get; set; }
}

internal class OrderDeliverySchedulingMap : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.Property(x => x.ScheduledDeliveryTimeZoneId).HasMaxLength(128);
        builder.HasIndex(x => x.DeliverySlotId).HasDatabaseName("IX_Order_DeliverySlotId");
        builder.HasIndex(x => x.ScheduledDeliveryStartUtc).HasDatabaseName("IX_Order_ScheduledDeliveryStartUtc");
        builder.HasOne<DeliverySlot>().WithMany().HasForeignKey(x => x.DeliverySlotId)
            .HasConstraintName("FK_Order_DeliverySlot").OnDelete(DeleteBehavior.Restrict);
    }
}
