using FluentMigrator;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-06 15:30:00", "Core: Delivery scheduling")]
internal sealed class DeliverySchedulingMigration : Migration
{
    public override void Up()
    {
        if (!Schema.Table("DeliverySchedule").Exists())
        {
            Create.Table("DeliverySchedule").WithIdColumn()
                .WithColumn("StoreId").AsInt32().NotNullable()
                .WithColumn("ShippingMethodId").AsInt32().NotNullable()
                .WithColumn("IsActive").AsBoolean().NotNullable()
                .WithColumn("IsSelectionRequired").AsBoolean().NotNullable()
                .WithColumn("MinimumLeadTimeMinutes").AsInt32().NotNullable()
                .WithColumn("MaxBookingDays").AsInt32().NotNullable()
                .WithColumn("ReservationTimeoutMinutes").AsInt32().NotNullable()
                .WithColumn("TimeZoneId").AsString(128).NotNullable();
            Create.ForeignKey("FK_DeliverySchedule_Store").FromTable("DeliverySchedule").ForeignColumn("StoreId")
                .ToTable("Store").PrimaryColumn("Id");
            Create.ForeignKey("FK_DeliverySchedule_ShippingMethod").FromTable("DeliverySchedule").ForeignColumn("ShippingMethodId")
                .ToTable("ShippingMethod").PrimaryColumn("Id");
            Create.Index("UX_DeliverySchedule_Store_Method").OnTable("DeliverySchedule")
                .OnColumn("StoreId").Ascending()
                .OnColumn("ShippingMethodId").Ascending().WithOptions().Unique();
        }

        if (!Schema.Table("DeliveryWeeklyRule").Exists())
        {
            Create.Table("DeliveryWeeklyRule").WithIdColumn()
                .WithColumn("DeliveryScheduleId").AsInt32().NotNullable()
                .WithColumn("DayOfWeek").AsInt32().NotNullable()
                .WithColumn("StartMinute").AsInt32().NotNullable()
                .WithColumn("EndMinute").AsInt32().NotNullable()
                .WithColumn("Capacity").AsInt32().NotNullable()
                .WithColumn("IsActive").AsBoolean().NotNullable();
            Create.ForeignKey("FK_DeliveryWeeklyRule_Schedule").FromTable("DeliveryWeeklyRule").ForeignColumn("DeliveryScheduleId")
                .ToTable("DeliverySchedule").PrimaryColumn("Id");
            Create.Index("UX_DeliveryWeeklyRule_Start").OnTable("DeliveryWeeklyRule")
                .OnColumn("DeliveryScheduleId").Ascending()
                .OnColumn("DayOfWeek").Ascending()
                .OnColumn("StartMinute").Ascending().WithOptions().Unique();
        }

        if (!Schema.Table("DeliveryScheduleException").Exists())
        {
            Create.Table("DeliveryScheduleException").WithIdColumn()
                .WithColumn("DeliveryScheduleId").AsInt32().NotNullable()
                .WithColumn("Date").AsDate().NotNullable()
                .WithColumn("IsClosed").AsBoolean().NotNullable()
                .WithColumn("StartMinute").AsInt32().NotNullable()
                .WithColumn("EndMinute").AsInt32().NotNullable()
                .WithColumn("Capacity").AsInt32().NotNullable();
            Create.ForeignKey("FK_DeliveryScheduleException_Schedule").FromTable("DeliveryScheduleException").ForeignColumn("DeliveryScheduleId")
                .ToTable("DeliverySchedule").PrimaryColumn("Id");
            Create.Index("UX_DeliveryScheduleException_Start").OnTable("DeliveryScheduleException")
                .OnColumn("DeliveryScheduleId").Ascending()
                .OnColumn("Date").Ascending()
                .OnColumn("StartMinute").Ascending().WithOptions().Unique();
        }

        if (!Schema.Table("DeliverySlot").Exists())
        {
            Create.Table("DeliverySlot").WithIdColumn()
                .WithColumn("DeliveryScheduleId").AsInt32().NotNullable()
                .WithColumn("StartUtc").AsDateTime().NotNullable()
                .WithColumn("EndUtc").AsDateTime().NotNullable()
                .WithColumn("Capacity").AsInt32().NotNullable()
                .WithColumn("AllocatedCount").AsInt32().NotNullable()
                .WithColumn("IsActive").AsBoolean().NotNullable();
            Create.ForeignKey("FK_DeliverySlot_Schedule").FromTable("DeliverySlot").ForeignColumn("DeliveryScheduleId")
                .ToTable("DeliverySchedule").PrimaryColumn("Id");
            Create.Index("UX_DeliverySlot_Window").OnTable("DeliverySlot")
                .OnColumn("DeliveryScheduleId").Ascending()
                .OnColumn("StartUtc").Ascending()
                .OnColumn("EndUtc").Ascending().WithOptions().Unique();
        }

        if (!Schema.Table("DeliveryReservation").Exists())
        {
            Create.Table("DeliveryReservation").WithIdColumn()
                .WithColumn("DeliverySlotId").AsInt32().NotNullable()
                .WithColumn("CustomerId").AsInt32().NotNullable()
                .WithColumn("OrderGuid").AsGuid().NotNullable()
                .WithColumn("OrderId").AsInt32().Nullable()
                .WithColumn("Status").AsInt32().NotNullable()
                .WithColumn("CreatedOnUtc").AsDateTime().NotNullable()
                .WithColumn("ExpiresAtUtc").AsDateTime().Nullable()
                .WithColumn("UpdatedOnUtc").AsDateTime().NotNullable();
            Create.ForeignKey("FK_DeliveryReservation_Slot").FromTable("DeliveryReservation").ForeignColumn("DeliverySlotId")
                .ToTable("DeliverySlot").PrimaryColumn("Id");
            Create.ForeignKey("FK_DeliveryReservation_Order").FromTable("DeliveryReservation").ForeignColumn("OrderId")
                .ToTable("Order").PrimaryColumn("Id");
            Create.Index("UX_DeliveryReservation_OrderGuid").OnTable("DeliveryReservation")
                .OnColumn("OrderGuid").Ascending().WithOptions().Unique();
            Create.Index("IX_DeliveryReservation_Expiry").OnTable("DeliveryReservation")
                .OnColumn("Status").Ascending()
                .OnColumn("ExpiresAtUtc").Ascending();
        }

        if (!Schema.Table("Order").Column("DeliverySlotId").Exists())
        {
            Create.Column("DeliverySlotId").OnTable("Order").AsInt32().Nullable();
            Create.ForeignKey("FK_Order_DeliverySlot").FromTable("Order").ForeignColumn("DeliverySlotId")
                .ToTable("DeliverySlot").PrimaryColumn("Id");
            Create.Index("IX_Order_DeliverySlotId").OnTable("Order").OnColumn("DeliverySlotId").Ascending();
        }

        if (!Schema.Table("Order").Column("ScheduledDeliveryStartUtc").Exists())
            Create.Column("ScheduledDeliveryStartUtc").OnTable("Order").AsDateTime().Nullable();

        if (!Schema.Table("Order").Column("ScheduledDeliveryEndUtc").Exists())
            Create.Column("ScheduledDeliveryEndUtc").OnTable("Order").AsDateTime().Nullable();
    }

    public override void Down()
    {
        // Preserve delivery history and historical order snapshots.
    }
}
