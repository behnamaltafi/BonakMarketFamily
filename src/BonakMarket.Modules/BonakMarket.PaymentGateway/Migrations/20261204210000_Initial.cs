using FluentMigrator;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Data.Migrations;

namespace BonakMarket.PaymentGateway.Migrations;

[MigrationVersion("2026-12-04 21:00:00", "PaymentGateway: Payment attempt foundation")]
internal sealed class Initial : Migration
{
    public override void Up()
    {
        if (!Schema.Table("PaymentAttempt").Exists())
        {
            Create.Table("PaymentAttempt").WithIdColumn()
                .WithColumn("PublicId").AsGuid().NotNullable()
                .WithColumn("OrderId").AsInt32().NotNullable()
                .WithColumn("StoreId").AsInt32().NotNullable()
                .WithColumn("ProviderSystemName").AsString(128).NotNullable()
                .WithColumn("MerchantAccountId").AsGuid().NotNullable()
                .WithColumn("MerchantConfigurationId").AsGuid().NotNullable()
                .WithColumn("MerchantReference").AsGuid().NotNullable()
                .WithColumn("IdempotencyKey").AsGuid().NotNullable()
                .WithColumn("Amount").AsInt64().NotNullable()
                .WithColumn("CurrencyCode").AsString(3).NotNullable()
                .WithColumn("GatewayAmount").AsInt64().NotNullable()
                .WithColumn("GatewayAmountUnit").AsInt32().NotNullable()
                .WithColumn("Authority").AsString(256).Nullable()
                .WithColumn("ReferenceId").AsString(256).Nullable()
                .WithColumn("Status").AsInt32().NotNullable()
                .WithColumn("ApplicationStatus").AsInt32().NotNullable()
                .WithColumn("HoldsOrderReservation").AsBoolean().NotNullable()
                .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable()
                .WithColumn("UpdatedOnUtc").AsDateTime2().NotNullable()
                .WithColumn("ExpiresOnUtc").AsDateTime2().Nullable()
                .WithColumn("VerifiedOnUtc").AsDateTime2().Nullable()
                .WithColumn("Revision").AsGuid().NotNullable();

            Create.ForeignKey("FK_PaymentAttempt_Order").FromTable("PaymentAttempt").ForeignColumn("OrderId")
                .ToTable("Order").PrimaryColumn("Id");
        }

        if (!Schema.Table("PaymentAttempt").Index("UX_PaymentAttempt_PublicId").Exists())
        {
            Create.Index("UX_PaymentAttempt_PublicId").OnTable("PaymentAttempt")
                .OnColumn("PublicId").Ascending().WithOptions().Unique();
        }
        if (!Schema.Table("PaymentAttempt").Index("UX_PaymentAttempt_MerchantReference").Exists())
        {
            Create.Index("UX_PaymentAttempt_MerchantReference").OnTable("PaymentAttempt")
                .OnColumn("MerchantReference").Ascending().WithOptions().Unique();
        }
        if (!Schema.Table("PaymentAttempt").Index("UX_PaymentAttempt_OrderKey").Exists())
        {
            Create.Index("UX_PaymentAttempt_OrderKey").OnTable("PaymentAttempt")
                .OnColumn("OrderId").Ascending().OnColumn("IdempotencyKey").Ascending().WithOptions().Unique();
        }
        if (!Schema.Table("PaymentAttempt").Index("UX_PaymentAttempt_Authority").Exists())
        {
            Execute.Sql("CREATE UNIQUE INDEX [UX_PaymentAttempt_Authority] ON [PaymentAttempt] ([ProviderSystemName], [MerchantAccountId], [Authority]) WHERE [Authority] IS NOT NULL");
        }
        if (!Schema.Table("PaymentAttempt").Index("UX_PaymentAttempt_Reference").Exists())
        {
            Execute.Sql("CREATE UNIQUE INDEX [UX_PaymentAttempt_Reference] ON [PaymentAttempt] ([ProviderSystemName], [MerchantAccountId], [ReferenceId]) WHERE [ReferenceId] IS NOT NULL");
        }
        if (!Schema.Table("PaymentAttempt").Index("UX_PaymentAttempt_Reservation").Exists())
        {
            Execute.Sql("CREATE UNIQUE INDEX [UX_PaymentAttempt_Reservation] ON [PaymentAttempt] ([OrderId]) WHERE [HoldsOrderReservation] = 1");
        }
        if (!Schema.Table("PaymentAttempt").Index("UX_PaymentAttempt_Applied").Exists())
        {
            Execute.Sql("CREATE UNIQUE INDEX [UX_PaymentAttempt_Applied] ON [PaymentAttempt] ([OrderId]) WHERE [ApplicationStatus] = 20");
        }
        if (!Schema.Table("PaymentAttempt").Index("IX_PaymentAttempt_Order").Exists())
        {
            Create.Index("IX_PaymentAttempt_Order").OnTable("PaymentAttempt").OnColumn("OrderId").Ascending();
        }
        if (!Schema.Table("PaymentAttempt").Index("IX_PaymentAttempt_Reconciliation").Exists())
        {
            Create.Index("IX_PaymentAttempt_Reconciliation").OnTable("PaymentAttempt")
                .OnColumn("Status").Ascending().OnColumn("UpdatedOnUtc").Ascending();
        }
    }

    public override void Down()
    {
        // Preserve financial history and uncertain payment intents.
    }
}
