using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Search.Elasticsearch.Migrations;

[MigrationVersion("2026-12-17 14:00:00", "Elasticsearch: Sweep time boundary")]
internal sealed class SweepTimeBoundary : Migration
{
    public override void Up()
    {
        Alter.Table("SearchIndexGeneration")
            .AddColumn("SweepStartedOnUtc").AsDateTime2().Nullable()
            .AddColumn("LastCompletedSweepStartedOnUtc").AsDateTime2().Nullable();
    }

    public override void Down()
    {
        // Do not discard durable sweep evidence.
    }
}
