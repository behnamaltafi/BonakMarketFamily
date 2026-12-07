using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Messaging.Migrations;

[MigrationVersion("2026-12-02 21:00:00", "Messaging: safe retention")]
internal sealed class Retention : Migration
{
    public override void Up()
    {
        AddRetention("Outbox", "PublishedOnUtc", false);
        AddRetention("Inbox", "ProcessedOnUtc", true);
        if (!Schema.Table("MessagingHistory").Index("IX_MessagingHistory_Retention").Exists())
        {
            Create.Index("IX_MessagingHistory_Retention").OnTable("MessagingHistory")
                .OnColumn("Action").Ascending().OnColumn("FinishedOnUtc").Ascending().OnColumn("Id").Ascending();
        }
    }

    private void AddRetention(string kind, string completed, bool inbox)
    {
        string table = "Messaging" + kind + "Message";
        if (!Schema.Table(table).Column("RedactedOnUtc").Exists())
            Alter.Table(table).AddColumn("RedactedOnUtc").AsDateTime2().Nullable();
        if (!Schema.Table(table).Column("ContentFingerprint").Exists())
            Alter.Table(table).AddColumn("ContentFingerprint").AsString(64).Nullable();
        if (!Schema.Table(table).Column("CancelledOnUtc").Exists())
        {
            Alter.Table(table).AddColumn("CancelledOnUtc").AsDateTime2().Nullable();
            // Recover only known cancellation dates; never guess a retention cutoff.
            Execute.Sql($@"UPDATE m SET CancelledOnUtc = a.FinishedOnUtc
FROM {table} m CROSS APPLY (
    SELECT MAX(h.FinishedOnUtc) FinishedOnUtc FROM MessagingHistory h
    WHERE h.IsInbox = {(inbox ? 1 : 0)} AND h.MessageRowId = m.Id AND h.Action = 'manual_cancel'
) a WHERE m.Status = 5 AND m.CancelledOnUtc IS NULL");
        }
        AddIndex(table, "IX_Messaging" + kind + "_Redaction", completed);
        AddIndex(table, "IX_Messaging" + kind + "_Cancelled", "CancelledOnUtc");
    }

    private void AddIndex(string table, string index, string date)
    {
        if (!Schema.Table(table).Index(index).Exists())
        {
            Create.Index(index).OnTable(table).OnColumn("Status").Ascending()
                .OnColumn("RedactedOnUtc").Ascending().OnColumn(date).Ascending().OnColumn("Id").Ascending();
        }
    }

    public override void Down()
    {
        // Never restore deleted content or remove durable deduplication markers.
    }
}
