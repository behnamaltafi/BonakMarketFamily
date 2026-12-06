using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Domain;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Defines a recurring local-time delivery window.</summary>
public class DeliveryWeeklyRule : BaseEntity
{
    /// <summary>Gets or sets the schedule identifier.</summary>
    public int DeliveryScheduleId { get; set; }

    /// <summary>Gets or sets the local day of week.</summary>
    public DayOfWeek DayOfWeek { get; set; }

    /// <summary>Gets or sets the start minute of the local day (0–1439).</summary>
    public int StartMinute { get; set; }

    /// <summary>Gets or sets the exclusive end minute (1–1440).</summary>
    public int EndMinute { get; set; }

    /// <summary>Gets or sets the maximum number of orders.</summary>
    public int Capacity { get; set; }

    /// <summary>Gets or sets whether the weekly rule is active.</summary>
    public bool IsActive { get; set; } = true;
}

internal class DeliveryWeeklyRuleMap : IEntityTypeConfiguration<DeliveryWeeklyRule>
{
    public void Configure(EntityTypeBuilder<DeliveryWeeklyRule> builder)
    {
        builder.HasOne<DeliverySchedule>().WithMany().HasForeignKey(x => x.DeliveryScheduleId).HasConstraintName("FK_DeliveryWeeklyRule_Schedule").OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.DeliveryScheduleId, x.DayOfWeek, x.StartMinute }).IsUnique().HasDatabaseName("UX_DeliveryWeeklyRule_Start");
    }
}
