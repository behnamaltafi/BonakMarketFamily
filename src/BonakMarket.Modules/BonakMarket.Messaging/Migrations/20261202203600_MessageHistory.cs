using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Messaging.Migrations;

[MigrationVersion("2026-12-02 20:36:00", "Messaging: attempt and operator history")]
internal sealed class CreateMessageHistory : Migration
{
    public override void Up()
    {
        const string table = "MessagingHistory";
        if (!Schema.Table(table).Exists())
        {
            Create.Table(table)
                .WithColumn("Id").AsInt32().PrimaryKey().Identity()
                .WithColumn("IsInbox").AsBoolean().NotNullable()
                .WithColumn("MessageRowId").AsInt32().NotNullable()
                .WithColumn("AttemptNumber").AsInt32().NotNullable()
                .WithColumn("LockId").AsGuid().Nullable()
                .WithColumn("Action").AsString(32).NotNullable()
                .WithColumn("Outcome").AsString(32).NotNullable()
                .WithColumn("ErrorCode").AsString(120).Nullable()
                .WithColumn("ActorCustomerId").AsInt32().Nullable()
                .WithColumn("Reason").AsString(500).Nullable()
                .WithColumn("StartedOnUtc").AsDateTime2().NotNullable()
                .WithColumn("FinishedOnUtc").AsDateTime2().Nullable();
        }

        if (!Schema.Table(table).Index("IX_MessagingHistory_Row").Exists())
        {
            Create.Index("IX_MessagingHistory_Row").OnTable(table)
                .OnColumn("IsInbox").Ascending().OnColumn("MessageRowId").Ascending()
                .OnColumn("Id").Ascending();
        }

        if (!Schema.Table(table).Index("UX_MessagingHistory_Lock").Exists())
        {
            Execute.Sql("CREATE UNIQUE INDEX UX_MessagingHistory_Lock ON MessagingHistory (LockId) WHERE LockId IS NOT NULL");
        }
    }

    public override void Down()
    {
        // Preserve operational history on module removal.
    }
}
