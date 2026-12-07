using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.ERP.Migrations;

[MigrationVersion("2026-12-02 22:30:00", "ERP: Customer lookup monitoring")]
internal sealed class CustomerMonitoring : Migration
{
    public override void Up()
    {
        Alter.Table("ErpCustomerMapping")
            .AddColumn("LookupAttemptCount").AsInt32().NotNullable().WithDefaultValue(0)
            .AddColumn("NextLookupRetryUtc").AsDateTime2().Nullable();
        Create.Index("IX_ErpCustomerMapping_LookupRetry").OnTable("ErpCustomerMapping")
            .OnColumn("NextLookupRetryUtc").Ascending().OnColumn("Id").Ascending();

        Alter.Table("ErpSyncRun")
            .AddColumn("CustomerMappingId").AsInt32().Nullable()
            .AddColumn("AttemptNumber").AsInt32().Nullable();
        Create.Index("IX_ErpSyncRun_CustomerMapping").OnTable("ErpSyncRun")
            .OnColumn("CustomerMappingId").Ascending().OnColumn("StartedUtc").Descending();
    }

    public override void Down()
    {
        // Preserve operational history and outstanding retry state during rollback.
    }
}
