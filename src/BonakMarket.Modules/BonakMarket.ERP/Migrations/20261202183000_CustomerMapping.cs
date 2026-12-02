using FluentMigrator;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Data.Migrations;

namespace BonakMarket.ERP.Migrations;

[MigrationVersion("2026-12-02 18:30:00", "ERP: Customer relationship mapping")]
internal sealed class CustomerMapping : Migration
{
    public override void Up()
    {
        Create.Table("ErpCustomerMapping").WithIdColumn()
            .WithColumn("CustomerId").AsInt32().NotNullable()
            .WithColumn("CompanyCode").AsString(80).NotNullable()
            .WithColumn("SourceCode").AsString(80).NotNullable()
            .WithColumn("ErpCustomerId").AsString(150).Nullable()
            .WithColumn("ErpCustomerCode").AsString(150).Nullable()
            .WithColumn("ReferenceCode").AsString(100).NotNullable()
            .WithColumn("Status").AsInt32().NotNullable()
            .WithColumn("LastLookupUtc").AsDateTime2().Nullable()
            .WithColumn("LastSyncedUtc").AsDateTime2().Nullable()
            .WithColumn("LastErrorCode").AsString(100).Nullable()
            .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable()
            .WithColumn("UpdatedOnUtc").AsDateTime2().NotNullable()
            .WithColumn("ApprovedAmbiguity").AsBoolean().NotNullable()
            .WithColumn("ReviewedByCustomerId").AsInt32().Nullable()
            .WithColumn("ReviewedOnUtc").AsDateTime2().Nullable()
            .WithColumn("Revision").AsGuid().NotNullable();

        Create.Index("UX_ErpCustomerMapping_Local").OnTable("ErpCustomerMapping")
            .OnColumn("CompanyCode").Ascending().OnColumn("SourceCode").Ascending().OnColumn("CustomerId").Ascending().WithOptions().Unique();
        Execute.Sql("CREATE UNIQUE INDEX [UX_ErpCustomerMapping_External] ON [ErpCustomerMapping] ([CompanyCode], [SourceCode], [ErpCustomerId]) WHERE [ErpCustomerId] IS NOT NULL");
        Create.Index("UX_ErpCustomerMapping_Reference").OnTable("ErpCustomerMapping")
            .OnColumn("ReferenceCode").Ascending().WithOptions().Unique();
        Create.Index("IX_ErpCustomerMapping_Customer").OnTable("ErpCustomerMapping").OnColumn("CustomerId").Ascending();
        Create.ForeignKey("FK_ErpCustomerMapping_Customer").FromTable("ErpCustomerMapping").ForeignColumn("CustomerId")
            .ToTable("Customer").PrimaryColumn("Id").OnDelete(System.Data.Rule.Cascade);
    }

    public override void Down()
    {
        // Preserve external identity and uncertain-write state on rollback.
    }
}
