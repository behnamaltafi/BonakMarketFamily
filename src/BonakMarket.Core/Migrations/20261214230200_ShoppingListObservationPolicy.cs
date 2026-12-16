using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-14 23:02:00", "Core: Shopping list observation policy epoch")]
internal sealed class ShoppingListObservationPolicyMigration : Migration
{
    public override void Up()
    {
        if (!Schema.Table("ShoppingListObservation").Column("PolicyRevision").Exists())
        {
            Create.Column("PolicyRevision").OnTable("ShoppingListObservation").AsAnsiString(32).Nullable();
        }
    }

    public override void Down()
    {
        // Preserve observation state.
    }
}
