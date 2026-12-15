using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Stores;

namespace BonakMarket.Core.Checkout.ShoppingLists;

internal sealed class ShoppingListMap : IEntityTypeConfiguration<ShoppingList>
{
    public void Configure(EntityTypeBuilder<ShoppingList> builder)
    {
        builder.ToTable("ShoppingList");
        builder.Property(x => x.NotifyBackInStock).HasDefaultValue(false);
        builder.Property(x => x.NotifyPriceDrop).HasDefaultValue(false);
        builder.Property(x => x.NotifyDiscount).HasDefaultValue(false);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(ShoppingListLimits.MaxNameLength);
        builder.Property(x => x.NameKey).IsRequired().HasMaxLength(ShoppingListLimits.FingerprintLength).IsUnicode(false);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId)
            .HasConstraintName("FK_ShoppingList_Customer").OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Store>().WithMany().HasForeignKey(x => x.StoreId)
            .HasConstraintName("FK_ShoppingList_Store").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.CustomerId, x.StoreId, x.NameKey }).IsUnique()
            .HasDatabaseName("UX_ShoppingList_Owner_Name");
        builder.HasIndex(x => x.StoreId).HasDatabaseName("IX_ShoppingList_Store");
    }
}
