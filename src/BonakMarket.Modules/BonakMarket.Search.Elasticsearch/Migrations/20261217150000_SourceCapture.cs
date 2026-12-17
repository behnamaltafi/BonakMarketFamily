using FluentMigrator;
using BonakMarket.Core.Data.Migrations;

namespace BonakMarket.Search.Elasticsearch.Migrations;

[MigrationVersion("2026-12-17 15:00:00", "Elasticsearch: Source capture metadata")]
internal sealed class SourceCapture : Migration
{
    public override void Up()
    {
        Create.Table("SearchCaptureCheckpoint")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("IndexNamespace").AsString(40).NotNullable()
            .WithColumn("CoverageEpoch").AsGuid().NotNullable()
            .WithColumn("SourceSignature").AsString(64).NotNullable()
            .WithColumn("CapturedThroughVersion").AsInt64().NotNullable()
            .WithColumn("BootstrapKind").AsInt32().NotNullable()
            .WithColumn("BootstrapCursor").AsInt32().NotNullable()
            .WithColumn("BootstrapComplete").AsBoolean().NotNullable()
            .WithColumn("RequiredSweepAfterVersion").AsInt64().NotNullable()
            .WithColumn("FailureCode").AsString(80).Nullable()
            .WithColumn("UpdatedOnUtc").AsDateTime2().NotNullable()
            .WithColumn("RowVersion").AsCustom("rowversion").NotNullable();
        Create.Index("UX_SearchCaptureCheckpoint_Epoch").OnTable("SearchCaptureCheckpoint")
            .OnColumn("IndexNamespace").Ascending().OnColumn("CoverageEpoch").Ascending()
            .WithOptions().Unique();

        Create.Table("SearchReferenceOwner")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("IndexNamespace").AsString(40).NotNullable()
            .WithColumn("CoverageEpoch").AsGuid().NotNullable()
            .WithColumn("SourceKind").AsInt32().NotNullable()
            .WithColumn("SourceRowId").AsInt32().NotNullable()
            .WithColumn("ProductId").AsInt32().NotNullable();
        Create.Index("UX_SearchReferenceOwner_Source").OnTable("SearchReferenceOwner")
            .OnColumn("IndexNamespace").Ascending().OnColumn("CoverageEpoch").Ascending()
            .OnColumn("SourceKind").Ascending().OnColumn("SourceRowId").Ascending()
            .WithOptions().Unique();
    }

    public override void Down()
    {
        // Preserve coverage and owner evidence. No native table or CT setting is changed here.
    }
}
