using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Search.Elasticsearch.Migrations;

[MigrationVersion("2026-12-17 13:00:00", "Elasticsearch: Publication dispatch fence")]
internal sealed class PublicationDispatch : Migration
{
    public override void Up()
    {
        Alter.Table("SearchIndexBuild")
            .AddColumn("PublicationDispatchedOnUtc").AsDateTime2().Nullable()
            .AddColumn("PublicationEpochVersion").AsInt64().NotNullable().WithDefaultValue(0L);
    }

    public override void Down()
    {
        // Preserve unresolved external publication evidence.
    }
}
