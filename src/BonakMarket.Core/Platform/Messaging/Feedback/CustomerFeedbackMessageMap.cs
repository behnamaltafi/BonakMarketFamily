using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BonakMarket.Core.Messaging;

internal sealed class CustomerFeedbackMessageMap : IEntityTypeConfiguration<CustomerFeedbackMessage>
{
    public void Configure(EntityTypeBuilder<CustomerFeedbackMessage> builder)
    {
        builder.ToTable("CustomerFeedbackMessage");
        builder.Property(x => x.Message).IsRequired().HasMaxLength(CustomerFeedback.MessageLimit);
        builder.HasOne<CustomerFeedback>().WithMany(x => x.Messages).HasForeignKey(x => x.FeedbackId)
            .HasConstraintName("FK_CustomerFeedbackMessage_Feedback").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.FeedbackId, x.Id }).HasDatabaseName("IX_CustomerFeedbackMessage_Thread");
        builder.HasIndex(x => x.SenderId).HasDatabaseName("IX_CustomerFeedbackMessage_Sender");
    }
}
