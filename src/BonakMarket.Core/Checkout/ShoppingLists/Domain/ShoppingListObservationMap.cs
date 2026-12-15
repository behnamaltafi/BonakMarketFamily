using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BonakMarket.Core.Checkout.ShoppingLists;

internal sealed class ShoppingListObservationMap : IEntityTypeConfiguration<ShoppingListObservation>
{
    public void Configure(EntityTypeBuilder<ShoppingListObservation> builder)
    {
        builder.ToTable("ShoppingListObservation");
        builder.HasOne<ShoppingListItem>().WithMany().HasForeignKey(x => x.ShoppingListItemId)
            .HasConstraintName("FK_ShoppingListObservation_Item").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.ShoppingListItemId).IsUnique()
            .HasDatabaseName("UX_ShoppingListObservation_Item");
        builder.HasIndex(x => new { x.NextCheckUtc, x.Id })
            .HasDatabaseName("IX_ShoppingListObservation_Due");
        builder.Property(x => x.UnitPrice).HasPrecision(28, 8);
        builder.Property(x => x.PriceBasis).HasMaxLength(ShoppingListLimits.FingerprintLength).IsUnicode(false);
        builder.Property(x => x.PolicyRevision).HasMaxLength(32).IsUnicode(false);
        builder.Property(x => x.Revision).IsConcurrencyToken();
    }
}
