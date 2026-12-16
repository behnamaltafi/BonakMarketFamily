using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Search.Elasticsearch.Migrations;

[MigrationVersion("2026-12-16 22:30:00", "Elasticsearch: Durable index coordination")]
internal sealed class Initial : Migration
{
    public override void Up()
    {
        Create.Table("SearchIndexBuild")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("IndexNamespace").AsString(40).NotNullable()
            .WithColumn("GenerationId").AsGuid().NotNullable()
            .WithColumn("SchemaVersion").AsInt32().NotNullable()
            .WithColumn("State").AsInt32().NotNullable()
            .WithColumn("HighWaterProductId").AsInt32().NotNullable()
            .WithColumn("LanguageIdsJson").AsString(1024).NotNullable()
            .WithColumn("LanguageOffset").AsInt32().NotNullable()
            .WithColumn("LastProductId").AsInt32().NotNullable()
            .WithColumn("AcknowledgedDocuments").AsInt64().NotNullable()
            .WithColumn("SourceVersion").AsInt64().NotNullable()
            .WithColumn("LeaseOwner").AsGuid().Nullable()
            .WithColumn("LeaseUntilUtc").AsDateTime2().Nullable()
            .WithColumn("Attempt").AsInt32().NotNullable()
            .WithColumn("NextRetryUtc").AsDateTime2().Nullable()
            .WithColumn("Paused").AsBoolean().NotNullable()
            .WithColumn("FailureCode").AsString(80).Nullable()
            .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable()
            .WithColumn("UpdatedOnUtc").AsDateTime2().NotNullable()
            .WithColumn("RowVersion").AsCustom("rowversion").NotNullable();
        Create.Index("UX_SearchIndexBuild_Namespace").OnTable("SearchIndexBuild")
            .OnColumn("IndexNamespace").Ascending().WithOptions().Unique();

        Create.Table("SearchIndexWork")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("IndexNamespace").AsString(40).NotNullable()
            .WithColumn("ProductId").AsInt32().NotNullable()
            .WithColumn("Revision").AsInt64().NotNullable()
            .WithColumn("ProcessedRevision").AsInt64().NotNullable()
            .WithColumn("ChangedOnUtc").AsDateTime2().NotNullable()
            .WithColumn("RowVersion").AsCustom("rowversion").NotNullable();
        Create.Index("UX_SearchIndexWork_Product").OnTable("SearchIndexWork")
            .OnColumn("IndexNamespace").Ascending().OnColumn("ProductId").Ascending().WithOptions().Unique();
        Create.Index("IX_SearchIndexWork_Changed").OnTable("SearchIndexWork")
            .OnColumn("IndexNamespace").Ascending().OnColumn("ChangedOnUtc").Ascending()
            .OnColumn("Id").Ascending();
    }

    public override void Down()
    {
        // Preserve durable ownership, versions and dirty product state.
        // Destructive cleanup requires separate approval.
    }
}
