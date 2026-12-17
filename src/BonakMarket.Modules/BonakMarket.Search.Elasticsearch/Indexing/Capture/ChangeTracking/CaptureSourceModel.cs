using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Stores;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

internal static class CaptureSourceModel
{
    internal static CaptureSourceTable[] GetTables(SmartDbContext db) =>
    [
        Resolve<Product>(db, CaptureSourceKind.Product),
        Resolve<ProductCategory>(db, CaptureSourceKind.Category),
        Resolve<ProductManufacturer>(db, CaptureSourceKind.Manufacturer),
        Resolve<LocalizedProperty>(db, CaptureSourceKind.Localization),
        Resolve<StoreMapping>(db, CaptureSourceKind.Store)
    ];

    // Do not optimize unknown mappings, global query filters or discriminators.
    // The SQL reader separately verifies physical column metadata and masks.
    internal static string[] GetProductProjectionColumns(SmartDbContext db)
    {
        var entity = db.Model.FindEntityType(typeof(Product));
        if (entity == null || entity.BaseType != null || entity.GetDeclaredQueryFilters().Count != 0 || entity.FindDiscriminatorProperty() != null ||
            string.IsNullOrEmpty(entity.GetTableName()))
            return null;

        var table = StoreObjectIdentifier.Table(entity.GetTableName(), entity.GetSchema());
        var columns = ProductIndexFields.IndexedProperties
            .Select(name => entity.FindProperty(name)?.GetColumnName(table)).ToArray();
        return columns.All(x => !string.IsNullOrEmpty(x)) &&
            columns.Distinct(StringComparer.OrdinalIgnoreCase).Count() == columns.Length ? columns : null;
    }

    private static CaptureSourceTable Resolve<TEntity>(SmartDbContext db, CaptureSourceKind kind)
    {
        var entity = db.Model.FindEntityType(typeof(TEntity));
        var key = entity?.FindPrimaryKey();
        string name = entity?.GetTableName();
        string schema = entity?.GetSchema() ?? db.Model.GetDefaultSchema();
        if (string.IsNullOrEmpty(name) || key?.Properties.Count != 1 ||
            key.Properties[0].Name != "Id" || key.Properties[0].ClrType != typeof(int))
            throw new InvalidOperationException("The source table model is incompatible with change tracking.");

        var storeObject = StoreObjectIdentifier.Table(name, entity.GetSchema());
        string column = key.Properties[0].GetColumnName(storeObject);
        if (string.IsNullOrEmpty(column))
            throw new InvalidOperationException("The source primary key mapping is unavailable.");

        // Verify the same object resolves from the EF name in the current database.
        string qualified = Quote(schema ?? "dbo") + "." + Quote(name);
        string efName = schema == null ? Quote(name) : qualified;
        return new(kind, qualified, efName, Quote(column));
    }

    private static string Quote(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128)
            throw new InvalidOperationException("The native source identifier is invalid.");
        return "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }
}
