using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Search.Elasticsearch.Migrations;

[MigrationVersion("2026-12-17 17:00:00", "Elasticsearch: Captured projection fence")]
internal sealed class ProjectionFence : Migration
{
    public override void Up()
    {
        Alter.Table("SearchCaptureCheckpoint")
            .AddColumn("ProjectionFenceEstablished").AsBoolean().NotNullable().WithDefaultValue(false);
    }

    public override void Down()
    {
        // Preserve the established boundary; older binaries must be fenced.
    }
}
