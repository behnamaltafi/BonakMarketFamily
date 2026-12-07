using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Domain;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Replaces weekly rules for a specified local calendar date.</summary>
public class DeliveryScheduleException : BaseEntity
{
    /// <summary>Gets or sets the schedule identifier.</summary>
    public int DeliveryScheduleId { get; set; }

    /// <summary>Gets or sets the local calendar date.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Gets or sets whether the entire local date is closed.</summary>
    public bool IsClosed { get; set; }

    /// <summary>Gets or sets the start minute; zero for a closure.</summary>
    public int StartMinute { get; set; }

    /// <summary>Gets or sets the exclusive end minute; zero for a closure.</summary>
    public int EndMinute { get; set; }

    /// <summary>Gets or sets the override capacity; zero for a closure.</summary>
    public int Capacity { get; set; }
}

internal class DeliveryScheduleExceptionMap : IEntityTypeConfiguration<DeliveryScheduleException>
{
    public void Configure(EntityTypeBuilder<DeliveryScheduleException> builder)
    {
        builder.HasOne<DeliverySchedule>().WithMany().HasForeignKey(x => x.DeliveryScheduleId).HasConstraintName("FK_DeliveryScheduleException_Schedule").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.DeliveryScheduleId, x.Date, x.StartMinute }).IsUnique().HasDatabaseName("UX_DeliveryScheduleException_Start");
    }
}
