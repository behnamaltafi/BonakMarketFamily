using System.Data;
using FluentMigrator;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Core.Messaging;
using BonakMarket.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-13 09:00:00", "Core: Private customer feedback")]
internal sealed class CustomerFeedbackMigration : Migration
{
    public override void Up()
    {
        if (!Schema.Table("CustomerFeedback").Exists())
        {
            Create.Table("CustomerFeedback").WithIdColumn()
                .WithColumn("CustomerId").AsInt32().NotNullable()
                .WithColumn("StoreId").AsInt32().NotNullable()
                .WithColumn("OrderId").AsInt32().Nullable()
                .WithColumn("RequestKey").AsGuid().NotNullable()
                .WithColumn("Subject").AsString(CustomerFeedback.SubjectLimit).NotNullable()
                .WithColumn("Type").AsInt32().NotNullable()
                .WithColumn("Status").AsInt32().NotNullable()
                .WithColumn("Revision").AsInt32().NotNullable()
                .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable()
                .WithColumn("UpdatedOnUtc").AsDateTime2().NotNullable()
                .WithColumn("ClosedOnUtc").AsDateTime2().Nullable();
            Create.ForeignKey("FK_CustomerFeedback_Customer").FromTable("CustomerFeedback").ForeignColumn("CustomerId")
                .ToTable("Customer").PrimaryColumn("Id").OnDelete(Rule.Cascade);
            Create.ForeignKey("FK_CustomerFeedback_Store").FromTable("CustomerFeedback").ForeignColumn("StoreId")
                .ToTable("Store").PrimaryColumn("Id").OnDelete(Rule.Cascade);
            Create.Index("UX_CustomerFeedback_Request").OnTable("CustomerFeedback")
                .OnColumn("CustomerId").Ascending().OnColumn("StoreId").Ascending().OnColumn("RequestKey").Ascending()
                .WithOptions().Unique();
            Create.Index("IX_CustomerFeedback_Owner").OnTable("CustomerFeedback")
                .OnColumn("CustomerId").Ascending().OnColumn("StoreId").Ascending().OnColumn("UpdatedOnUtc").Ascending().OnColumn("Id").Ascending();
            Create.Index("IX_CustomerFeedback_Queue").OnTable("CustomerFeedback")
                .OnColumn("StoreId").Ascending().OnColumn("Status").Ascending().OnColumn("UpdatedOnUtc").Ascending().OnColumn("Id").Ascending();
        }
        if (!Schema.Table("CustomerFeedbackMessage").Exists())
        {
            Create.Table("CustomerFeedbackMessage").WithIdColumn()
                .WithColumn("FeedbackId").AsInt32().NotNullable()
                .WithColumn("SenderId").AsInt32().Nullable()
                .WithColumn("IsStaff").AsBoolean().NotNullable()
                .WithColumn("Message").AsString(CustomerFeedback.MessageLimit).NotNullable()
                .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable();
            Create.ForeignKey("FK_CustomerFeedbackMessage_Feedback").FromTable("CustomerFeedbackMessage").ForeignColumn("FeedbackId")
                .ToTable("CustomerFeedback").PrimaryColumn("Id").OnDelete(Rule.Cascade);
            Create.Index("IX_CustomerFeedbackMessage_Thread").OnTable("CustomerFeedbackMessage")
                .OnColumn("FeedbackId").Ascending().OnColumn("Id").Ascending();
            Create.Index("IX_CustomerFeedbackMessage_Sender").OnTable("CustomerFeedbackMessage").OnColumn("SenderId").Ascending();
        }
    }

    public override void Down()
    {
        // Preserve private conversations on application rollback.
    }
}
