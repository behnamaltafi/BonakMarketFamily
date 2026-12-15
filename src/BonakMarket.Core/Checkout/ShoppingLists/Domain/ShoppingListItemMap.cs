using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BonakMarket.Core.Checkout.ShoppingLists;

internal sealed class ShoppingListItemMap : IEntityTypeConfiguration<ShoppingListItem>
{
    public void Configure(EntityTypeBuilder<ShoppingListItem> builder)
    {
        builder.ToTable("ShoppingListItem");
        builder.Property(x => x.VariantSelection).IsRequired().HasMaxLength(ShoppingListLimits.MaxSelectionLength);
        builder.Property(x => x.SelectionKey).IsRequired().HasMaxLength(ShoppingListLimits.FingerprintLength).IsUnicode(false);
        builder.HasOne<ShoppingList>().WithMany().HasForeignKey(x => x.ShoppingListId)
            .HasConstraintName("FK_ShoppingListItem_List").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.ShoppingListId, x.ProductId, x.SelectionKey }).IsUnique()
            .HasDatabaseName("UX_ShoppingListItem_Selection");
    }
}
