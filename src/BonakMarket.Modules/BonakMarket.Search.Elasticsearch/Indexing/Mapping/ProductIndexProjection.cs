using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Data.Caching;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Seo;
using BonakMarket.Core.Stores;
using BonakMarket.Search.Elasticsearch.Documents;

namespace BonakMarket.Search.Elasticsearch.Indexing.Mapping;

// Reads a bounded page of committed native catalog data. The caller owns snapshot,
// generation and version fences; this reader neither writes SQL nor calls Elasticsearch.
internal sealed class ProductIndexProjection(SmartDbContext db)
{
    private const int MaxBatchSize = 500;
    private const int MaxRelatedRowsPerBatch = 32000;
    private const int MaxTextLength = 16000;
    private const int MaxNameLength = 4096;
    private const int MaxTranslationRowsPerProduct = 8;
    private const int MaxPageTextCharacters = 8_000_000;

    internal async Task<IReadOnlyList<ProductIndexDocument>> ReadPageAsync(
        int languageId, int afterProductId, int highWaterProductId, int batchSize, long sourceVersion, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterProductId);
        ArgumentOutOfRangeException.ThrowIfLessThan(highWaterProductId, afterProductId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(batchSize, MaxBatchSize);
        return await ReadAsync(languageId, db.Set<Product>().AsNoTracking().AsNoCaching().ApplyStandardFilter()
            .Where(x => !x.Deleted && x.Id > afterProductId && x.Id <= highWaterProductId)
            .OrderBy(x => x.Id).Take(batchSize), sourceVersion, ct);
    }

    // Read the current committed state for explicitly affected products, not event payloads.
    // A missing, deleted, unpublished or system product becomes a versioned tombstone.
    internal async Task<IReadOnlyList<ProductIndexDocument>> ReadChangesAsync(
        int languageId, IReadOnlyList<int> productIds, long sourceVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productIds.Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(productIds.Count, MaxBatchSize);
        if (productIds.Any(x => x <= 0))
            throw new ArgumentException("Invalid affected product identifier.", nameof(productIds));

        var ids = productIds.Distinct().OrderBy(x => x).ToArray();
        var documents = await ReadAsync(languageId, db.Set<Product>().AsNoTracking().AsNoCaching().ApplyStandardFilter()
            .Where(x => !x.Deleted && ids.Contains(x.Id)).OrderBy(x => x.Id), sourceVersion, ct);
        var byId = documents.ToDictionary(x => x.ProductId);
        return ids.Select(id => byId.TryGetValue(id, out var document) ? document :
            ProductIndexDocument.Tombstone(id, languageId, sourceVersion)).ToArray();
    }

    private async Task<IReadOnlyList<ProductIndexDocument>> ReadAsync(int languageId,
        IQueryable<Product> source, long sourceVersion, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(languageId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceVersion);
        ct.ThrowIfCancellationRequested();

        if (!await db.Set<Language>().AsNoTracking().AsNoCaching().AnyAsync(x => x.Id == languageId && x.Published, ct))
            throw new InvalidOperationException("The index language is not published.");

        // Bound large SQL text columns before materializing the page. The same
        // caller-owned snapshot protects these checks and the projection below.
        if (await source.AnyAsync(x => x.Name.Length > MaxTextLength ||
            x.ShortDescription.Length > MaxTextLength || x.MetaKeywords.Length > MaxTextLength ||
            x.Sku.Length > MaxNameLength || x.Gtin.Length > MaxNameLength ||
            x.ManufacturerPartNumber.Length > MaxNameLength, ct))
            throw new InvalidOperationException("A catalog index field exceeds its configured size limit.");

        // Explicit projection avoids lazy loading, merged variant identifiers and customer context.
        var rows = await source.Select(x => new
            {
                x.Id, x.Name, x.ShortDescription, x.MetaKeywords, x.Sku, x.Gtin,
                x.ManufacturerPartNumber, x.Published, x.Deleted, x.Visibility,
                x.LimitedToStores, x.SubjectToAcl
            }).ToListAsync(ct);

        if (rows.Count == 0)
            return Array.Empty<ProductIndexDocument>();

        long baseCharacters = rows.Sum(x => (long)(x.Name?.Length ?? 0) +
            (x.ShortDescription?.Length ?? 0) + (x.MetaKeywords?.Length ?? 0));
        if (baseCharacters > MaxPageTextCharacters)
            throw new InvalidOperationException("The catalog index page exceeds its text budget.");

        var ids = rows.Select(x => x.Id).ToArray();
        var entityName = NamedEntity.GetEntityName<Product>();
        var translationLimit = rows.Count * MaxTranslationRowsPerProduct;
        var translationQuery = db.Set<LocalizedProperty>().AsNoTracking().AsNoCaching()
            .Where(x => ids.Contains(x.EntityId) && x.LanguageId == languageId &&
                x.LocaleKeyGroup == nameof(Product) && !x.IsHidden &&
                (x.LocaleKey == nameof(Product.Name) || x.LocaleKey == nameof(Product.ShortDescription) ||
                    x.LocaleKey == nameof(Product.MetaKeywords)));
        // Bound SQL-side payload before materialization, including unbounded localized columns.
        // A consistent caller-owned snapshot is required across this check and the fetch.
        if (await translationQuery.AnyAsync(x => x.LocaleValue.Length > MaxTextLength, ct))
            throw new InvalidOperationException("A localized index field exceeds its configured size limit.");
        var translationCharacters = await translationQuery.SumAsync(x => (long?)x.LocaleValue.Length, ct) ?? 0;
        if (translationCharacters > MaxPageTextCharacters - baseCharacters)
            throw new InvalidOperationException("The localized catalog index page exceeds its text budget.");
        var translations = await translationQuery.OrderBy(x => x.Id)
            .Select(x => new { x.EntityId, x.LocaleKey, x.LocaleValue })
            .Take(translationLimit + 1).ToListAsync(ct);
        if (translations.Count > translationLimit)
            throw new InvalidOperationException("The localized catalog index page exceeds its row budget.");
        var localized = translations.ToLookup(x => (x.EntityId, x.LocaleKey), x => x.LocaleValue);

        var stores = await db.Set<StoreMapping>().AsNoTracking().AsNoCaching()
            .Where(x => x.EntityName == entityName && ids.Contains(x.EntityId))
            .Select(x => new { x.EntityId, x.StoreId }).Distinct()
            .Take(MaxRelatedRowsPerBatch + 1).ToListAsync(ct);
        EnsureComplete(stores.Count);
        var storeIds = stores.ToLookup(x => x.EntityId, x => x.StoreId);

        var categories = await db.Set<ProductCategory>().AsNoTracking().AsNoCaching()
            .Where(x => ids.Contains(x.ProductId) && !x.IsSystemMapping)
            .Select(x => new { x.ProductId, x.CategoryId }).Distinct()
            .Take(MaxRelatedRowsPerBatch + 1).ToListAsync(ct);
        EnsureComplete(categories.Count);
        var categoryIds = categories.ToLookup(x => x.ProductId, x => x.CategoryId);

        var brands = await db.Set<ProductManufacturer>().AsNoTracking().AsNoCaching()
            .Where(x => ids.Contains(x.ProductId))
            .Select(x => new { x.ProductId, x.ManufacturerId }).Distinct()
            .Take(MaxRelatedRowsPerBatch + 1).ToListAsync(ct);
        EnsureComplete(brands.Count);
        var brandIds = brands.ToLookup(x => x.ProductId, x => x.ManufacturerId);

        var result = new List<ProductIndexDocument>(rows.Count);
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var names = ProductIndexText.Names(Values(row.Id, nameof(Product.Name), row.Name));
            var compactNames = ProductIndexText.CompactNames(names);
            if (compactNames.Any(x => x.Length > MaxNameLength))
                throw new InvalidOperationException("A normalized index name exceeds the keyword mapping limit.");
            var descriptions = ProductIndexText.Descriptions(
                Values(row.Id, nameof(Product.ShortDescription), row.ShortDescription));
            var keywords = ProductIndexText.Names(Values(row.Id, nameof(Product.MetaKeywords), row.MetaKeywords));

            if ((row.Sku?.Length ?? 0) > MaxNameLength || (row.Gtin?.Length ?? 0) > MaxNameLength ||
                (row.ManufacturerPartNumber?.Length ?? 0) > MaxNameLength)
                throw new InvalidOperationException("An index identifier exceeds the keyword mapping limit.");

            // Fail the page rather than silently truncate a document or omit matching text.
            result.Add(new ProductIndexDocument
            {
                ProductId = row.Id,
                LanguageId = languageId,
                Name = names,
                NormalizedName = compactNames,
                Sku = row.Sku,
                Gtin = row.Gtin,
                Mpn = row.ManufacturerPartNumber,
                ShortDescription = descriptions,
                Keywords = keywords,
                BrandIds = brandIds[row.Id].OrderBy(x => x).ToArray(),
                CategoryIds = categoryIds[row.Id].OrderBy(x => x).ToArray(),
                StoreIds = storeIds[row.Id].OrderBy(x => x).ToArray(),
                LimitedToStores = row.LimitedToStores,
                SubjectToAcl = row.SubjectToAcl,
                Published = row.Published,
                Deleted = row.Deleted,
                Visibility = (int)row.Visibility,
                UpdatedVersion = sourceVersion
            });
        }
        return result;

        IEnumerable<string> Values(int id, string key, string fallback)
        {
            foreach (var value in localized[(id, key)].Prepend(fallback))
            {
                if (value != null && value.Length > MaxTextLength)
                    throw new InvalidOperationException("A catalog index field exceeds its configured size limit.");
                yield return value;
            }
        }
    }

    private static void EnsureComplete(int count)
    {
        if (count > MaxRelatedRowsPerBatch)
            throw new InvalidOperationException("A catalog index page exceeds the relationship limit.");
    }
}
