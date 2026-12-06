using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Core.Data;

public partial class SmartDbContext
{
    /// <summary>Delivery booking policies.</summary>
    public DbSet<DeliverySchedule> DeliverySchedules { get; set; }

    /// <summary>Weekly delivery windows.</summary>
    public DbSet<DeliveryWeeklyRule> DeliveryWeeklyRules { get; set; }

    /// <summary>Local calendar exceptions.</summary>
    public DbSet<DeliveryScheduleException> DeliveryScheduleExceptions { get; set; }

    /// <summary>Materialized delivery slots.</summary>
    public DbSet<DeliverySlot> DeliverySlots { get; set; }

    /// <summary>Delivery capacity allocations.</summary>
    public DbSet<DeliveryReservation> DeliveryReservations { get; set; }
}
