using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Core.Checkout.Orders;

namespace BonakMarket.PaymentGateway.Domain;

internal sealed class PaymentAttemptMap : IEntityTypeConfiguration<PaymentAttempt>
{
    public void Configure(EntityTypeBuilder<PaymentAttempt> builder)
    {
        builder.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId)
            .HasConstraintName("FK_PaymentAttempt_Order").OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => x.PublicId).IsUnique().HasDatabaseName("UX_PaymentAttempt_PublicId");
        builder.HasIndex(x => x.MerchantReference).IsUnique().HasDatabaseName("UX_PaymentAttempt_MerchantReference");
        builder.HasIndex(x => new { x.OrderId, x.IdempotencyKey }).IsUnique().HasDatabaseName("UX_PaymentAttempt_OrderKey");
        builder.HasIndex(x => new { x.ProviderSystemName, x.MerchantAccountId, x.Authority })
            .IsUnique().HasDatabaseName("UX_PaymentAttempt_Authority").HasFilter("[Authority] IS NOT NULL");
        builder.HasIndex(x => new { x.ProviderSystemName, x.MerchantAccountId, x.ReferenceId })
            .IsUnique().HasDatabaseName("UX_PaymentAttempt_Reference").HasFilter("[ReferenceId] IS NOT NULL");
        builder.HasIndex(x => x.OrderId, "UX_PaymentAttempt_Reservation")
            .IsUnique().HasDatabaseName("UX_PaymentAttempt_Reservation").HasFilter("[HoldsOrderReservation] = 1");
        builder.HasIndex(x => x.OrderId, "UX_PaymentAttempt_Applied")
            .IsUnique().HasDatabaseName("UX_PaymentAttempt_Applied").HasFilter("[ApplicationStatus] = 20");
        builder.HasIndex(x => new { x.Status, x.UpdatedOnUtc })
            .HasDatabaseName("IX_PaymentAttempt_Reconciliation");
        builder.HasIndex(x => x.OrderId, "IX_PaymentAttempt_Order")
            .HasDatabaseName("IX_PaymentAttempt_Order");
    }
}
