using System.Data;
using FluentMigrator;
using FluentMigrator.SqlServer;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-14 22:01:00", "Core: Product notification history")]
internal sealed class ProductNotificationHistoryMigration : Migration
{
    private const string TableName = "CustomerNotification";
    private const string OrderIndex = "UX_CustomerNotification_Order_Kind";
    private const string StockIndex = "UX_CustomerNotification_StockSubscription";

    public override void Up()
    {
        var table = Schema.Table(TableName);
        bool hasProduct = table.Column("ProductId").Exists();
        bool hasSubscription = table.Column("StockSubscriptionId").Exists();
        if (hasProduct && hasSubscription)
        {
            // A fresh model may already contain the complete schema.
            return;
        }

        if (hasProduct || hasSubscription)
        {
            throw new InvalidOperationException("Incomplete product notification schema; inspect migration state.");
        }

        // SQL Server requires the existing index to be removed before altering
        // the nullability of its key column. Recreate the order FK unchanged.
        // SQLite cannot ALTER COLUMN; its small child table is rebuilt below.
        IfDatabase("SqlServer", "MySql", "Postgres").Delete.ForeignKey("FK_CustomerNotification_Order").OnTable(TableName);
        IfDatabase("SqlServer", "MySql", "Postgres").Delete.Index(OrderIndex).OnTable(TableName);
        IfDatabase("SqlServer", "MySql", "Postgres").Alter.Column("OrderId")
            .OnTable(TableName).AsInt32().Nullable();
        IfDatabase("SqlServer", "MySql", "Postgres").Create.Column("ProductId")
            .OnTable(TableName).AsInt32().Nullable();
        IfDatabase("SqlServer", "MySql", "Postgres").Create.Column("StockSubscriptionId")
            .OnTable(TableName).AsInt32().Nullable();

        IfDatabase("SqlServer").Create.Index(OrderIndex).OnTable(TableName)
            .OnColumn("OrderId").Ascending().OnColumn("Kind").Ascending().WithOptions().Unique()
            .WithOptions().Filter("([OrderId] IS NOT NULL)");
        IfDatabase("SqlServer").Create.Index(StockIndex).OnTable(TableName)
            .OnColumn("StockSubscriptionId").Ascending().WithOptions().Unique()
            .WithOptions().Filter("([StockSubscriptionId] IS NOT NULL)");

        IfDatabase("MySql", "Postgres").Create.Index(OrderIndex).OnTable(TableName)
            .OnColumn("OrderId").Ascending().OnColumn("Kind").Ascending().WithOptions().Unique();
        IfDatabase("MySql", "Postgres").Create.Index(StockIndex).OnTable(TableName)
            .OnColumn("StockSubscriptionId").Ascending().WithOptions().Unique();

        IfDatabase("SqlServer", "MySql", "Postgres").Create.ForeignKey("FK_CustomerNotification_Order")
            .FromTable(TableName).ForeignColumn("OrderId").ToTable("Order").PrimaryColumn("Id").OnDelete(Rule.Cascade);

        IfDatabase("SQLite").Execute.Sql("""
            CREATE TABLE "CustomerNotification_ProductUpgrade" (
                "Id" INTEGER PRIMARY KEY AUTOINCREMENT,
                "CustomerId" INTEGER NOT NULL,
                "StoreId" INTEGER NOT NULL,
                "OrderId" INTEGER NULL,
                "ProductId" INTEGER NULL,
                "StockSubscriptionId" INTEGER NULL,
                "Kind" INTEGER NOT NULL,
                "CreatedOnUtc" TEXT NOT NULL,
                "ReadOnUtc" TEXT NULL,
                CONSTRAINT "FK_CustomerNotification_Order" FOREIGN KEY ("OrderId") REFERENCES "Order" ("Id") ON DELETE CASCADE
            );
            INSERT INTO "CustomerNotification_ProductUpgrade"
                ("Id", "CustomerId", "StoreId", "OrderId", "Kind", "CreatedOnUtc", "ReadOnUtc")
                SELECT "Id", "CustomerId", "StoreId", "OrderId", "Kind", "CreatedOnUtc", "ReadOnUtc" FROM "CustomerNotification";
            DROP TABLE "CustomerNotification";
            ALTER TABLE "CustomerNotification_ProductUpgrade" RENAME TO "CustomerNotification";
            CREATE UNIQUE INDEX "UX_CustomerNotification_Order_Kind" ON "CustomerNotification" ("OrderId", "Kind");
            CREATE UNIQUE INDEX "UX_CustomerNotification_StockSubscription" ON "CustomerNotification" ("StockSubscriptionId");
            CREATE INDEX "IX_CustomerNotification_Owner_Created" ON "CustomerNotification" ("CustomerId", "StoreId", "CreatedOnUtc", "Id");
            CREATE INDEX "IX_CustomerNotification_Owner_Read" ON "CustomerNotification" ("CustomerId", "StoreId", "ReadOnUtc");
            """);
    }

    public override void Down()
    {
        // Do not discard product or order history.
    }
}
