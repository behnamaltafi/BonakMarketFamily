using System.Data;
using FluentMigrator;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-14 23:00:00", "Core: Shopping list observations")]
internal sealed class ShoppingListObservationsMigration : Migration
{
    public override void Up()
    {
        if (Schema.Table("ShoppingListObservation").Exists())
        {
            return;
        }

        Create.Table("ShoppingListObservation").WithIdColumn()
            .WithColumn("ShoppingListItemId").AsInt32().NotNullable()
            .WithColumn("Available").AsBoolean().Nullable()
            .WithColumn("UnitPrice").AsDecimal(28, 8).Nullable()
            .WithColumn("Discounted").AsBoolean().Nullable()
            .WithColumn("PriceBasis").AsAnsiString(ShoppingListLimits.FingerprintLength).Nullable()
            .WithColumn("NextCheckUtc").AsDateTime2().NotNullable()
            .WithColumn("Revision").AsGuid().NotNullable();
        Create.ForeignKey("FK_ShoppingListObservation_Item")
            .FromTable("ShoppingListObservation").ForeignColumn("ShoppingListItemId")
            .ToTable("ShoppingListItem").PrimaryColumn("Id").OnDelete(Rule.Cascade);
        Create.Index("UX_ShoppingListObservation_Item").OnTable("ShoppingListObservation")
            .OnColumn("ShoppingListItemId").Ascending().WithOptions().Unique();
        Create.Index("IX_ShoppingListObservation_Due").OnTable("ShoppingListObservation")
            .OnColumn("NextCheckUtc").Ascending().OnColumn("Id").Ascending();
    }

    public override void Down()
    {
        // Preserve observation state on rollback.
    }
}
