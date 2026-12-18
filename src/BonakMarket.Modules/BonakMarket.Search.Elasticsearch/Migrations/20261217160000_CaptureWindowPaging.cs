using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Search.Elasticsearch.Migrations;

[MigrationVersion("2026-12-17 16:00:00", "Elasticsearch: Resumable capture window")]
internal sealed class CaptureWindowPaging : Migration
{
    public override void Up()
    {
        Alter.Table("SearchCaptureCheckpoint")
            .AddColumn("WindowThroughVersion").AsInt64().Nullable()
            .AddColumn("WindowSourceKind").AsInt32().NotNullable().WithDefaultValue(0)
            .AddColumn("WindowCursorVersion").AsInt64().NotNullable().WithDefaultValue(0L)
            .AddColumn("WindowCursorRowId").AsInt32().NotNullable().WithDefaultValue(0);
    }

    public override void Down()
    {
        // Preserve the open window and checkpoint; do not silently skip changes.
    }
}
