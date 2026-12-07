using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Messaging.Migrations;

[MigrationVersion("2026-12-02 18:06:00", "Messaging: Initial")]
internal sealed class Initial : Migration
{
    public override void Up()
    {
        CreateMessages("MessagingOutboxMessage", "Outbox", false);
        CreateMessages("MessagingInboxMessage", "Inbox", true);
    }

    private void CreateMessages(string table, string kind, bool inbox)
    {
        string route = inbox ? "ConsumerName" : "Destination";
        string created = inbox ? "ReceivedOnUtc" : "CreatedOnUtc";
        string completed = inbox ? "ProcessedOnUtc" : "PublishedOnUtc";

        if (!Schema.Table(table).Exists())
        {
            Create.Table(table)
                .WithColumn("Id").AsInt32().PrimaryKey().Identity()
                .WithColumn("MessageId").AsGuid().NotNullable()
                .WithColumn("MessageType").AsString(200).NotNullable()
                .WithColumn("MessageVersion").AsInt32().NotNullable()
                .WithColumn("Payload").AsCustom("nvarchar(max)").NotNullable()
                .WithColumn("Headers").AsCustom("nvarchar(max)").Nullable()
                .WithColumn("Source").AsString(120).NotNullable()
                .WithColumn(route).AsString(120).NotNullable()
                .WithColumn("CorrelationId").AsGuid().Nullable()
                .WithColumn("CausationId").AsGuid().Nullable()
                .WithColumn("PartitionKey").AsString(200).Nullable()
                .WithColumn("StoreId").AsInt32().Nullable()
                .WithColumn("Status").AsInt32().NotNullable()
                .WithColumn("Priority").AsInt32().NotNullable()
                .WithColumn("AttemptCount").AsInt32().NotNullable()
                .WithColumn("MaxAttempts").AsInt32().NotNullable()
                .WithColumn(created).AsDateTime2().NotNullable()
                .WithColumn("AvailableOnUtc").AsDateTime2().NotNullable()
                .WithColumn("NextRetryOnUtc").AsDateTime2().Nullable()
                .WithColumn("LastAttemptOnUtc").AsDateTime2().Nullable()
                .WithColumn(completed).AsDateTime2().Nullable()
                .WithColumn("LastError").AsString(2000).Nullable()
                .WithColumn("LockId").AsGuid().Nullable()
                .WithColumn("LockedUntilUtc").AsDateTime2().Nullable()
                .WithColumn("RowVersion").AsCustom("rowversion").NotNullable();
        }

        string unique = $"UX_Messaging{kind}_Message";
        if (!Schema.Table(table).Index(unique).Exists())
        {
            if (inbox)
            {
                Create.Index(unique).OnTable(table).OnColumn("MessageId").Ascending()
                    .OnColumn(route).Ascending().WithOptions().Unique();
            }
            else
            {
                Create.Index(unique).OnTable(table).OnColumn("MessageId").Ascending().WithOptions().Unique();
            }
        }

        EnsureQueueIndex(table, $"IX_Messaging{kind}_Available", "AvailableOnUtc");
        EnsureQueueIndex(table, $"IX_Messaging{kind}_Retry", "NextRetryOnUtc");
        EnsureQueueIndex(table, $"IX_Messaging{kind}_Lease", "LockedUntilUtc");
        EnsureQueueIndex(table, $"IX_Messaging{kind}_Retention", completed);

        string correlation = $"IX_Messaging{kind}_Correlation";
        if (!Schema.Table(table).Index(correlation).Exists())
        {
            Create.Index(correlation).OnTable(table).OnColumn("CorrelationId").Ascending();
        }
    }

    private void EnsureQueueIndex(string table, string name, string dateColumn)
    {
        if (!Schema.Table(table).Index(name).Exists())
        {
            Create.Index(name).OnTable(table)
                .OnColumn("Status").Ascending()
                .OnColumn(dateColumn).Ascending()
                .OnColumn("Id").Ascending();
        }
    }

    public override void Down()
    {
        // Intentionally preserve durable messages and deduplication records.
        // Destructive cleanup requires a separately approved migration.
    }
}
