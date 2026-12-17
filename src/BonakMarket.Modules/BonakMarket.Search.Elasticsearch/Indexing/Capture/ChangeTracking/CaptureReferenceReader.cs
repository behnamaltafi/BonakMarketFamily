using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Seo;
using BonakMarket.Core.Stores;
using BonakMarket.Data.Caching;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// Same eligibility as ProductIndexProjection, across all languages.
internal sealed class CaptureReferenceReader(SmartDbContext db)
{
    internal Task<CaptureReference[]> ReadPageAsync(CaptureSourceKind kind, int afterId, int limit, CancellationToken ct) =>
        Source(kind).Where(x => x.RowId > afterId).OrderBy(x => x.RowId).Take(limit).ToArrayAsync(ct);

    internal Task<CaptureReference[]> ReadCurrentAsync(CaptureSourceKind kind, int[] rowIds, CancellationToken ct) =>
        Source(kind).Where(x => rowIds.Contains(x.RowId)).ToArrayAsync(ct);

    private IQueryable<CaptureReference> Source(CaptureSourceKind kind) => kind switch
    {
        CaptureSourceKind.Category => db.Set<ProductCategory>().AsNoTracking().AsNoCaching()
            .Where(x => !x.IsSystemMapping).Select(x => new CaptureReference { RowId = x.Id, ProductId = x.ProductId }),
        CaptureSourceKind.Manufacturer => db.Set<ProductManufacturer>().AsNoTracking().AsNoCaching()
            .Select(x => new CaptureReference { RowId = x.Id, ProductId = x.ProductId }),
        CaptureSourceKind.Localization => db.Set<LocalizedProperty>().AsNoTracking().AsNoCaching()
            .Where(x => x.LocaleKeyGroup == nameof(Product) && !x.IsHidden &&
                (x.LocaleKey == nameof(Product.Name) || x.LocaleKey == nameof(Product.ShortDescription) ||
                    x.LocaleKey == nameof(Product.MetaKeywords)))
            .Select(x => new CaptureReference { RowId = x.Id, ProductId = x.EntityId }),
        CaptureSourceKind.Store => db.Set<StoreMapping>().AsNoTracking().AsNoCaching()
            .Where(x => x.EntityName == NamedEntity.GetEntityName<Product>())
            .Select(x => new CaptureReference { RowId = x.Id, ProductId = x.EntityId }),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
