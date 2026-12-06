using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-06 15:32:00", "Core: Delivery schedule version")]
internal sealed class DeliveryScheduleVersionMigration : Migration
{
    public override void Up()
    {
        if (!Schema.Table("DeliverySchedule").Column("Version").Exists())
            Create.Column("Version").OnTable("DeliverySchedule").AsInt32().NotNullable().WithDefaultValue(1);
    }

    public override void Down()
    {
        // Preserve the version used by existing configurations.
    }
}
