using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-14 16:00:00", "Core: Shopping list notification preferences")]
internal sealed class ShoppingListNotificationPreferencesMigration : Migration
{
    public override void Up()
    {
        foreach (var column in new[] { "NotifyBackInStock", "NotifyPriceDrop", "NotifyDiscount" })
        {
            if (!Schema.Table("ShoppingList").Column(column).Exists())
            {
                Alter.Table("ShoppingList").AddColumn(column).AsBoolean().NotNullable().WithDefaultValue(false);
            }
        }
    }

    public override void Down()
    {
        // Preserve customer opt-in preferences on application rollback.
    }
}
