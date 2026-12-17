using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Search.Elasticsearch.Migrations;

[MigrationVersion("2026-12-17 11:00:00", "Elasticsearch: Generation lifecycle metadata")]
internal sealed class GenerationLifecycle : Migration
{
    public override void Up()
    {
        Create.Table("SearchIndexGeneration")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("IndexNamespace").AsString(40).NotNullable()
            .WithColumn("GenerationId").AsGuid().NotNullable()
            .WithColumn("SchemaVersion").AsInt32().NotNullable()
            .WithColumn("LanguageIdsJson").AsString(1024).NotNullable()
            .WithColumn("BaselineComplete").AsBoolean().NotNullable()
            .WithColumn("LastAcknowledgedBatchVersion").AsInt64().NotNullable()
            .WithColumn("SweepStartVersion").AsInt64().Nullable()
            .WithColumn("LastCompletedSweepStartVersion").AsInt64().Nullable()
            .WithColumn("LastCompletedSweepVersion").AsInt64().Nullable()
            .WithColumn("LastSweepCompletedOnUtc").AsDateTime2().Nullable()
            .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable()
            .WithColumn("UpdatedOnUtc").AsDateTime2().NotNullable()
            .WithColumn("RowVersion").AsCustom("rowversion").NotNullable();
        Create.Index("UX_SearchIndexGeneration_Identity").OnTable("SearchIndexGeneration")
            .OnColumn("IndexNamespace").Ascending().OnColumn("GenerationId").Ascending().WithOptions().Unique();

        Alter.Table("SearchIndexBuild")
            .AddColumn("ActiveGenerationId").AsGuid().Nullable()
            .AddColumn("PreviousGenerationId").AsGuid().Nullable()
            .AddColumn("PublicationOperationId").AsGuid().Nullable()
            .AddColumn("PublicationTargetGenerationId").AsGuid().Nullable()
            .AddColumn("PublicationStartedOnUtc").AsDateTime2().Nullable();
    }

    public override void Down()
    {
        // Preserve concrete generation identities and publication recovery state.
        // Destructive downgrade requires explicit operational review.
    }
}
