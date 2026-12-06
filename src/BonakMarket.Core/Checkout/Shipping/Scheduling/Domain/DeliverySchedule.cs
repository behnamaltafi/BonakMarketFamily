using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Domain;
using BonakMarket.Core.Stores;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Defines delivery booking policy for a store and shipping method.</summary>
public class DeliverySchedule : BaseEntity
{
    /// <summary>Gets or sets the store identifier.</summary>
    public int StoreId { get; set; }

    /// <summary>Gets or sets the native shipping method identifier.</summary>
    public int ShippingMethodId { get; set; }

    /// <summary>Gets or sets whether booking is enabled.</summary>
    public bool IsActive { get; set; }

    /// <summary>Gets or sets whether a delivery slot is required.</summary>
    public bool IsSelectionRequired { get; set; }

    /// <summary>Gets or sets the minimum lead time in minutes.</summary>
    public int MinimumLeadTimeMinutes { get; set; } = 120;

    /// <summary>Gets or sets the number of local calendar days available for booking, including today.</summary>
    public int MaxBookingDays { get; set; } = 7;

    /// <summary>Gets or sets the provisional hold duration in minutes.</summary>
    public int ReservationTimeoutMinutes { get; set; } = 15;

    /// <summary>Gets or sets the optimistic configuration version.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Gets or sets the IANA or system time zone identifier.</summary>
    public string TimeZoneId { get; set; } = "Asia/Tehran";
}

internal class DeliveryScheduleMap : IEntityTypeConfiguration<DeliverySchedule>
{
    public void Configure(EntityTypeBuilder<DeliverySchedule> builder)
    {
        builder.HasOne<Store>().WithMany().HasForeignKey(x => x.StoreId).HasConstraintName("FK_DeliverySchedule_Store").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ShippingMethod>().WithMany().HasForeignKey(x => x.ShippingMethodId).HasConstraintName("FK_DeliverySchedule_ShippingMethod").OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.Property(x => x.TimeZoneId).IsRequired().HasMaxLength(128);
        builder.HasIndex(x => new { x.StoreId, x.ShippingMethodId }).IsUnique().HasDatabaseName("UX_DeliverySchedule_Store_Method");
    }
}
