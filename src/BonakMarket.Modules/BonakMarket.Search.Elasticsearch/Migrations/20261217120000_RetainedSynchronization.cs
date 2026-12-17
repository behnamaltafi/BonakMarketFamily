using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Search.Elasticsearch.Migrations;

[MigrationVersion("2026-12-17 12:00:00", "Elasticsearch: Retained generation synchronization")]
internal sealed class RetainedSynchronization : Migration
{
    public override void Up()
    {
        Alter.Table("SearchIndexBuild")
            .AddColumn("RetainedCursor").AsInt32().NotNullable().WithDefaultValue(0)
            .AddColumn("RetainedAttempt").AsInt32().NotNullable().WithDefaultValue(0)
            .AddColumn("RetainedNextRetryUtc").AsDateTime2().Nullable();
    }

    public override void Down()
    {
        // Retain synchronization progress on downgrade.
    }
}
