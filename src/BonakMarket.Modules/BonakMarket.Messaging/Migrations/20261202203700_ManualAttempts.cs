using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Messaging.Migrations;

[MigrationVersion("2026-12-02 20:37:00", "Messaging: manual retry allowance")]
internal sealed class ManualAttempts : Migration
{
    public override void Up()
    {
        foreach (string table in new[] { "MessagingOutboxMessage", "MessagingInboxMessage" })
        {
            if (!Schema.Table(table).Column("ManualAttemptsGranted").Exists())
                Alter.Table(table).AddColumn("ManualAttemptsGranted").AsInt32().NotNullable().WithDefaultValue(0);
        }
    }

    public override void Down()
    {
        // Preserve manual retry budgets and history.
    }
}
