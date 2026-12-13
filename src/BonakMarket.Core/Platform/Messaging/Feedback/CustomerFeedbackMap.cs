using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Stores;

namespace BonakMarket.Core.Messaging;

internal sealed class CustomerFeedbackMap : IEntityTypeConfiguration<CustomerFeedback>
{
    public void Configure(EntityTypeBuilder<CustomerFeedback> builder)
    {
        builder.ToTable("CustomerFeedback");
        builder.Property(x => x.Subject).IsRequired().HasMaxLength(CustomerFeedback.SubjectLimit);
        builder.Property(x => x.Revision).IsConcurrencyToken();
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId)
            .HasConstraintName("FK_CustomerFeedback_Customer").OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Store>().WithMany().HasForeignKey(x => x.StoreId)
            .HasConstraintName("FK_CustomerFeedback_Store").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.CustomerId, x.StoreId, x.RequestKey }).IsUnique()
            .HasDatabaseName("UX_CustomerFeedback_Request");
        builder.HasIndex(x => new { x.CustomerId, x.StoreId, x.UpdatedOnUtc, x.Id })
            .HasDatabaseName("IX_CustomerFeedback_Owner");
        builder.HasIndex(x => new { x.StoreId, x.Status, x.UpdatedOnUtc, x.Id })
            .HasDatabaseName("IX_CustomerFeedback_Queue");
    }
}
