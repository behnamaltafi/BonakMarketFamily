using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.PaymentGateway.Migrations;

[MigrationVersion("2026-12-05 06:00:00", "PaymentGateway: Durable callback candidate reference")]
internal sealed class ConfirmationCandidateReference : Migration
{
    public override void Up()
    {
        if (!Schema.Table("PaymentAttempt").Column("ConfirmationCandidateReferenceId").Exists())
        {
            Alter.Table("PaymentAttempt").AddColumn("ConfirmationCandidateReferenceId").AsString(256).Nullable();
        }
    }

    public override void Down()
    {
        // Preserve the original callback correlation candidate for reconciliation.
    }
}
