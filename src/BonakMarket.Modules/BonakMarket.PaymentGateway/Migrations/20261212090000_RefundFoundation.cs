using FluentMigrator;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Data.Migrations;

namespace BonakMarket.PaymentGateway.Migrations;

[MigrationVersion("2026-12-12 09:00:00", "PaymentGateway: Durable refund intents")]
internal sealed class RefundFoundation : Migration
{
    public override void Up()
    {
        if (!Schema.Table("PaymentRefund").Exists())
        {
            Create.Table("PaymentRefund").WithIdColumn()
                .WithColumn("PaymentAttemptId").AsInt32().NotNullable()
                .WithColumn("PublicId").AsGuid().NotNullable()
                .WithColumn("IdempotencyKey").AsGuid().NotNullable()
                .WithColumn("Amount").AsInt64().NotNullable()
                .WithColumn("NativeRefundedBefore").AsInt64().NotNullable()
                .WithColumn("Status").AsInt32().NotNullable()
                .WithColumn("HoldsReservation").AsBoolean().NotNullable()
                .WithColumn("CreatedBy").AsInt32().NotNullable()
                .WithColumn("SubmittedBy").AsInt32().Nullable()
                .WithColumn("ReviewedBy").AsInt32().Nullable()
                .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable()
                .WithColumn("UpdatedOnUtc").AsDateTime2().NotNullable()
                .WithColumn("SubmittedOnUtc").AsDateTime2().Nullable()
                .WithColumn("ReviewedOnUtc").AsDateTime2().Nullable()
                .WithColumn("BankStatus").AsInt32().Nullable()
                .WithColumn("TrackingReference").AsString(32).Nullable()
                .WithColumn("EvidenceReference").AsString(100).Nullable()
                .WithColumn("Revision").AsGuid().NotNullable();

            Create.ForeignKey("FK_PaymentRefund_PaymentAttempt").FromTable("PaymentRefund")
                .ForeignColumn("PaymentAttemptId").ToTable("PaymentAttempt").PrimaryColumn("Id");
        }

        if (!Schema.Table("PaymentRefund").Index("UX_PaymentRefund_PublicId").Exists())
        {
            Create.Index("UX_PaymentRefund_PublicId").OnTable("PaymentRefund")
                .OnColumn("PublicId").Ascending().WithOptions().Unique();
        }
        if (!Schema.Table("PaymentRefund").Index("UX_PaymentRefund_AttemptKey").Exists())
        {
            Create.Index("UX_PaymentRefund_AttemptKey").OnTable("PaymentRefund")
                .OnColumn("PaymentAttemptId").Ascending().OnColumn("IdempotencyKey").Ascending().WithOptions().Unique();
        }
        if (!Schema.Table("PaymentRefund").Index("UX_PaymentRefund_Reservation").Exists())
        {
            Execute.Sql("CREATE UNIQUE INDEX [UX_PaymentRefund_Reservation] ON [PaymentRefund] ([PaymentAttemptId]) WHERE [HoldsReservation] = 1");
        }
        if (!Schema.Table("PaymentRefund").Index("UX_PaymentRefund_Tracking").Exists())
        {
            Execute.Sql("CREATE UNIQUE INDEX [UX_PaymentRefund_Tracking] ON [PaymentRefund] ([TrackingReference]) WHERE [TrackingReference] IS NOT NULL");
        }
        if (!Schema.Table("PaymentRefund").Index("IX_PaymentRefund_AttemptStatus").Exists())
        {
            Create.Index("IX_PaymentRefund_AttemptStatus").OnTable("PaymentRefund")
                .OnColumn("PaymentAttemptId").Ascending().OnColumn("Status").Ascending();
        }
    }

    public override void Down()
    {
        // Preserve financial history and uncertain refund intents.
    }
}
