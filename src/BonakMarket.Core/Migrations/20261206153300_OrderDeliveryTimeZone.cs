using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-06 15:33:00", "Core: Order delivery time zone snapshot")]
internal sealed class OrderDeliveryTimeZoneMigration : Migration
{
    public override void Up()
    {
        if (!Schema.Table("Order").Column("ScheduledDeliveryTimeZoneId").Exists())
            Create.Column("ScheduledDeliveryTimeZoneId").OnTable("Order").AsString(128).Nullable();
    }

    public override void Down()
    {
        // Preserve the time zone snapshot on historical orders.
    }
}
