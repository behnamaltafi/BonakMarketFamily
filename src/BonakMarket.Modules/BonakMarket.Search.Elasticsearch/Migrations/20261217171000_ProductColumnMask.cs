using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Search.Elasticsearch.Migrations;

[MigrationVersion("2026-12-17 17:10:00", "Elasticsearch: Product column mask boundary")]
internal sealed class ProductColumnMask : Migration
{
    public override void Up()
    {
        Alter.Table("SearchCaptureCheckpoint")
            .AddColumn("ProductColumnMaskSafe").AsBoolean().NotNullable().WithDefaultValue(false);
    }

    public override void Down()
    {
        // Preserve the conservative carryover state.
    }
}
