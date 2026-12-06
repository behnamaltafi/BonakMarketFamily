using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-06 15:31:00", "Core: Delivery reservation version")]
internal sealed class DeliveryReservationVersionMigration : Migration
{
    public override void Up()
    {
        if (!Schema.Table("DeliveryReservation").Column("Version").Exists())
            Create.Column("Version").OnTable("DeliveryReservation").AsInt32().NotNullable().WithDefaultValue(1);
    }

    public override void Down()
    {
        // Preserve the version used by existing reservation transitions.
    }
}
