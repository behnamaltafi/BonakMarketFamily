using FluentMigrator;
using FluentMigrator.SqlServer;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-14 23:01:00", "Core: Shopping list notification history")]
internal sealed class ShoppingListNotificationHistoryMigration : Migration
{
    private const string TableName = "CustomerNotification";
    private const string IndexName = "UX_CustomerNotification_ListRevision_Kind";

    public override void Up()
    {
        var table = Schema.Table(TableName);
        bool hasList = table.Column("ShoppingListId").Exists();
        bool hasItem = table.Column("ShoppingListItemId").Exists();
        bool hasRevision = table.Column("ShoppingListObservationRevision").Exists();
        if (hasList && hasItem && hasRevision)
        {
            return;
        }

        if (hasList || hasItem || hasRevision)
        {
            throw new InvalidOperationException("Incomplete saved-list notification schema; inspect migration state.");
        }

        Create.Column("ShoppingListId").OnTable(TableName).AsInt32().Nullable();
        Create.Column("ShoppingListItemId").OnTable(TableName).AsInt32().Nullable();
        Create.Column("ShoppingListObservationRevision").OnTable(TableName).AsGuid().Nullable();

        IfDatabase("SqlServer").Create.Index(IndexName).OnTable(TableName)
            .OnColumn("ShoppingListObservationRevision").Ascending().OnColumn("Kind").Ascending()
            .WithOptions().Unique().WithOptions().Filter("([ShoppingListObservationRevision] IS NOT NULL)");
        IfDatabase("MySql", "Postgres", "SQLite").Create.Index(IndexName).OnTable(TableName)
            .OnColumn("ShoppingListObservationRevision").Ascending().OnColumn("Kind").Ascending()
            .WithOptions().Unique();
    }

    public override void Down()
    {
        // Preserve existing customer notification history on application rollback.
    }
}
