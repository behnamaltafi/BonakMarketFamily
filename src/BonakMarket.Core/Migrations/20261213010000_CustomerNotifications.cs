using System.Data;
using FluentMigrator;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-13 01:00:00", "Core: Customer order notifications")]
internal sealed class CustomerNotificationsMigration : Migration
{
    public override void Up()
    {
        if (Schema.Table("CustomerNotification").Exists())
        {
            return;
        }

        Create.Table("CustomerNotification").WithIdColumn()
            .WithColumn("CustomerId").AsInt32().NotNullable()
            .WithColumn("StoreId").AsInt32().NotNullable()
            .WithColumn("OrderId").AsInt32().NotNullable()
            .WithColumn("Kind").AsInt32().NotNullable()
            .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable()
            .WithColumn("ReadOnUtc").AsDateTime2().Nullable();
        Create.ForeignKey("FK_CustomerNotification_Order").FromTable("CustomerNotification").ForeignColumn("OrderId")
            .ToTable("Order").PrimaryColumn("Id").OnDelete(Rule.Cascade);
        Create.Index("UX_CustomerNotification_Order_Kind").OnTable("CustomerNotification")
            .OnColumn("OrderId").Ascending().OnColumn("Kind").Ascending().WithOptions().Unique();
        Create.Index("IX_CustomerNotification_Owner_Created").OnTable("CustomerNotification")
            .OnColumn("CustomerId").Ascending().OnColumn("StoreId").Ascending()
            .OnColumn("CreatedOnUtc").Ascending().OnColumn("Id").Ascending();
        Create.Index("IX_CustomerNotification_Owner_Read").OnTable("CustomerNotification")
            .OnColumn("CustomerId").Ascending().OnColumn("StoreId").Ascending().OnColumn("ReadOnUtc").Ascending();
    }

    public override void Down()
    {
        // Preserve the customer notification history on application rollback.
    }
}
