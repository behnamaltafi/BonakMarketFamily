using System.Data;
using FluentMigrator;
using BonakMarket.Core.Checkout.ShoppingLists;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Data.Migrations;

namespace BonakMarket.Core.Migrations;

[MigrationVersion("2026-12-12 20:00:00", "Core: Customer shopping lists")]
internal sealed class ShoppingListsMigration : Migration
{
    public override void Up()
    {
        if (!Schema.Table("ShoppingList").Exists())
        {
            Create.Table("ShoppingList").WithIdColumn()
                .WithColumn("CustomerId").AsInt32().NotNullable()
                .WithColumn("StoreId").AsInt32().NotNullable()
                .WithColumn("Name").AsString(ShoppingListLimits.MaxNameLength).NotNullable()
                .WithColumn("NameKey").AsAnsiString(ShoppingListLimits.FingerprintLength).NotNullable()
                .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable()
                .WithColumn("UpdatedOnUtc").AsDateTime2().NotNullable();
            Create.ForeignKey("FK_ShoppingList_Customer").FromTable("ShoppingList").ForeignColumn("CustomerId")
                .ToTable("Customer").PrimaryColumn("Id").OnDelete(Rule.Cascade);
            Create.ForeignKey("FK_ShoppingList_Store").FromTable("ShoppingList").ForeignColumn("StoreId")
                .ToTable("Store").PrimaryColumn("Id").OnDelete(Rule.Cascade);
            Create.Index("UX_ShoppingList_Owner_Name").OnTable("ShoppingList")
                .OnColumn("CustomerId").Ascending().OnColumn("StoreId").Ascending().OnColumn("NameKey").Ascending()
                .WithOptions().Unique();
            Create.Index("IX_ShoppingList_Store").OnTable("ShoppingList").OnColumn("StoreId").Ascending();
        }

        if (!Schema.Table("ShoppingListItem").Exists())
        {
            Create.Table("ShoppingListItem").WithIdColumn()
                .WithColumn("ShoppingListId").AsInt32().NotNullable()
                .WithColumn("ProductId").AsInt32().NotNullable()
                .WithColumn("Quantity").AsInt32().NotNullable()
                .WithColumn("VariantSelection").AsString(ShoppingListLimits.MaxSelectionLength).NotNullable()
                .WithColumn("SelectionKey").AsAnsiString(ShoppingListLimits.FingerprintLength).NotNullable()
                .WithColumn("CreatedOnUtc").AsDateTime2().NotNullable()
                .WithColumn("UpdatedOnUtc").AsDateTime2().NotNullable();
            Create.ForeignKey("FK_ShoppingListItem_List").FromTable("ShoppingListItem").ForeignColumn("ShoppingListId")
                .ToTable("ShoppingList").PrimaryColumn("Id").OnDelete(Rule.Cascade);
            Create.Index("UX_ShoppingListItem_Selection").OnTable("ShoppingListItem")
                .OnColumn("ShoppingListId").Ascending().OnColumn("ProductId").Ascending().OnColumn("SelectionKey").Ascending()
                .WithOptions().Unique();
        }
    }

    public override void Down()
    {
        // Preserve customer purchase plans on rollback.
    }
}
