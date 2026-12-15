using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BonakMarket.PaymentGateway.Domain;

internal sealed class PaymentRefundMap : IEntityTypeConfiguration<PaymentRefund>
{
    public void Configure(EntityTypeBuilder<PaymentRefund> builder)
    {
        builder.HasOne<PaymentAttempt>().WithMany().HasForeignKey(x => x.PaymentAttemptId)
            .HasConstraintName("FK_PaymentRefund_PaymentAttempt").OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => x.PublicId).IsUnique().HasDatabaseName("UX_PaymentRefund_PublicId");
        builder.HasIndex(x => new { x.PaymentAttemptId, x.IdempotencyKey })
            .IsUnique().HasDatabaseName("UX_PaymentRefund_AttemptKey");
        builder.HasIndex(x => x.PaymentAttemptId, "UX_PaymentRefund_Reservation")
            .IsUnique().HasDatabaseName("UX_PaymentRefund_Reservation").HasFilter("[HoldsReservation] = 1");
        builder.HasIndex(x => x.TrackingReference).IsUnique()
            .HasDatabaseName("UX_PaymentRefund_Tracking").HasFilter("[TrackingReference] IS NOT NULL");
        builder.HasIndex(x => new { x.PaymentAttemptId, x.Status }).HasDatabaseName("IX_PaymentRefund_AttemptStatus");
    }
}
