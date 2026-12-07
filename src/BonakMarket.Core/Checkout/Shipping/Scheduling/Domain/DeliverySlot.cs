using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Domain;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Represents a materialized delivery window and its order capacity.</summary>
public class DeliverySlot : BaseEntity
{
    /// <summary>Gets or sets the schedule identifier.</summary>
    public int DeliveryScheduleId { get; set; }

    /// <summary>Gets or sets the planned start in UTC.</summary>
    public DateTime StartUtc { get; set; }

    /// <summary>Gets or sets the planned end in UTC.</summary>
    public DateTime EndUtc { get; set; }

    /// <summary>Gets or sets the maximum number of orders.</summary>
    public int Capacity { get; set; }

    /// <summary>Gets or sets the number of held or confirmed reservations.</summary>
    public int AllocatedCount { get; set; }

    /// <summary>Gets or sets whether new reservations are accepted.</summary>
    public bool IsActive { get; set; } = true;
}

internal class DeliverySlotMap : IEntityTypeConfiguration<DeliverySlot>
{
    public void Configure(EntityTypeBuilder<DeliverySlot> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_DeliverySlot_Capacity", "Capacity > 0 AND AllocatedCount >= 0 AND AllocatedCount <= Capacity");
            t.HasCheckConstraint("CK_DeliverySlot_Window", "EndUtc > StartUtc");
        });
        builder.HasOne<DeliverySchedule>().WithMany().HasForeignKey(x => x.DeliveryScheduleId).HasConstraintName("FK_DeliverySlot_Schedule").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.DeliveryScheduleId, x.StartUtc, x.EndUtc }).IsUnique().HasDatabaseName("UX_DeliverySlot_Window");
    }
}
