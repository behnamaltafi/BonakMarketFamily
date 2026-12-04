using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.PaymentGateway.Migrations;

[MigrationVersion("2026-12-04 22:40:00", "PaymentGateway: Original order identity")]
internal sealed class OriginalOrderIdentity : Migration
{
    public override void Up()
    {
        var table = Schema.Table("PaymentAttempt");
        if (!table.Column("OriginalOrderGuid").Exists())
        {
            Alter.Table("PaymentAttempt").AddColumn("OriginalOrderGuid").AsGuid().Nullable();
        }
        if (!table.Column("OriginalCustomerId").Exists())
        {
            Alter.Table("PaymentAttempt").AddColumn("OriginalCustomerId").AsInt32().Nullable();
        }
    }

    public override void Down()
    {
        // Preserve the original ownership evidence. Never backfill from mutable orders.
    }
}
