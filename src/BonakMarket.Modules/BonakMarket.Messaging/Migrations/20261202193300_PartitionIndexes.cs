using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Messaging.Migrations;

[MigrationVersion("2026-12-02 19:33:00", "Messaging: Partition indexes")]
internal sealed class PartitionIndexes : Migration
{
    public override void Up()
    {
        EnsureIndex("MessagingOutboxMessage", "IX_MessagingOutbox_Partition", "Destination");
        EnsureIndex("MessagingInboxMessage", "IX_MessagingInbox_Partition", "ConsumerName");
    }

    private void EnsureIndex(string table, string index, string route)
    {
        if (!Schema.Table(table).Index(index).Exists())
        {
            Create.Index(index).OnTable(table)
                .OnColumn("PartitionKey").Ascending()
                .OnColumn("StoreId").Ascending()
                .OnColumn(route).Ascending()
                .OnColumn("Id").Ascending();
        }
    }

    public override void Down()
    {
        // Preserve indexes and durable data during module removal.
    }
}
