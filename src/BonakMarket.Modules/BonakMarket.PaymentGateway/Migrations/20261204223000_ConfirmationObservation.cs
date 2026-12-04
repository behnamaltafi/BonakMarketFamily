using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.PaymentGateway.Migrations;

[MigrationVersion("2026-12-04 22:30:00", "PaymentGateway: Durable confirmation observation")]
internal sealed class ConfirmationObservation : Migration
{
    public override void Up()
    {
        // Fresh native installs may already contain the mapped columns.
        var table = Schema.Table("PaymentAttempt");
        if (!table.Column("ConfirmationStartedOnUtc").Exists())
        {
            Alter.Table("PaymentAttempt").AddColumn("ConfirmationStartedOnUtc").AsDateTime2().Nullable();
        }
        if (!table.Column("ConfirmationObservedOnUtc").Exists())
        {
            Alter.Table("PaymentAttempt").AddColumn("ConfirmationObservedOnUtc").AsDateTime2().Nullable();
        }
        if (!table.Column("ConfirmationResponseStatus").Exists())
        {
            Alter.Table("PaymentAttempt").AddColumn("ConfirmationResponseStatus").AsInt32().Nullable();
        }
        if (!table.Column("ConfirmationReferenceId").Exists())
        {
            Alter.Table("PaymentAttempt").AddColumn("ConfirmationReferenceId").AsString(256).Nullable();
        }
        if (!table.Column("ConfirmationReportedAmount").Exists())
        {
            Alter.Table("PaymentAttempt").AddColumn("ConfirmationReportedAmount").AsInt64().Nullable();
        }
        if (!table.Column("ConfirmationMatchesRequest").Exists())
        {
            Alter.Table("PaymentAttempt").AddColumn("ConfirmationMatchesRequest").AsBoolean().Nullable();
        }
    }

    public override void Down()
    {
        // Keep financial observations and confirmation claims for reconciliation.
    }
}
