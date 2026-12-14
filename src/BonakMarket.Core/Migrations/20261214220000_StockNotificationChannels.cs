using FluentMigrator;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-14 22:00:00", "Core: Stock notification channel selection")]
internal sealed class StockNotificationChannelsMigration : Migration
{
    public override void Up()
    {
        const string table = "BackInStockSubscription";
        if (!Schema.Table(table).Column("Channel").Exists())
        {
            Create.Column("Channel").OnTable(table).AsInt32().NotNullable()
                .WithDefaultValue((int)StockNotificationChannel.Email);
        }

        if (!Schema.Table(table).Column("QueuedOnUtc").Exists())
        {
            Create.Column("QueuedOnUtc").OnTable(table).AsDateTime2().Nullable();
        }

        if (!Schema.Table(table).Index("IX_StockSubscription_Channel_Queue").Exists())
        {
            Create.Index("IX_StockSubscription_Channel_Queue").OnTable(table)
                .OnColumn("Channel").Ascending().OnColumn("QueuedOnUtc").Ascending()
                .OnColumn("StoreId").Ascending().OnColumn("Id").Ascending();
        }
    }

    public override void Down()
    {
        // Preserve the customer's selected channel and pending delivery state.
    }
}
