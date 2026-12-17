using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using Autofac;
using BonakMarket.Core;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Core.Catalog;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Catalog.Search;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Catalog.Pricing;
using BonakMarket.Core.Checkout.Cart;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Configuration;
using BonakMarket.StorefrontApi.Configuration;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Content.Media;
using BonakMarket.Core.Data;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Search;

namespace BonakMarket.StorefrontApi.Queries;

public sealed class ProductCatalogQueries(SmartDbContext db, ICatalogSearchService search,
    IWorkContext work, CatalogSettings catalogSettings, StorefrontRequestContext request, ICurrencyService currencies,
    IEnumerable<IStorefrontProductCandidateSource> candidateSources = null)
{
    // Only these three term fields are supported by the native LINQ visitor.
    // Use the same configured fields in all three search endpoints.
    internal static string[] SearchFields(SearchSettings settings) =>
        settings.GetSearchFields(false).Where(x => x == CatalogSearchQuery.KnownFilters.Name ||
            x == CatalogSearchQuery.KnownFilters.Sku || x == CatalogSearchQuery.KnownFilters.ShortDescription)
            .Distinct().ToArray();

    internal static bool? EffectiveStockFilter(ProductFilterRequest filter, SearchSettings settings) =>
        filter.InStock ?? (!string.IsNullOrWhiteSpace(filter.Search) && !settings.IncludeNotAvailable ? true : (bool?)null);

    internal static IQueryable<Product> ApplyStockFilter(IQueryable<Product> source, bool? inStock)
    {
        if (!inStock.HasValue) return source;
        // The current native AvailableOnly(false) visitor also selects available products.
        // Use its sellability predicate for both values, without changing the Core visitor.
        return source.Where(x => (
            x.ManageInventoryMethodId == (int)ManageInventoryMethod.DontManageStock ||
            (x.ManageInventoryMethodId == (int)ManageInventoryMethod.ManageStock &&
                (x.StockQuantity > 0 || x.BackorderModeId != (int)BackorderMode.NoBackorders)) ||
            (x.ManageInventoryMethodId == (int)ManageInventoryMethod.ManageStockByAttributes &&
                x.ProductVariantAttributeCombinations.Any(v => v.IsActive && (v.StockQuantity > 0 || v.AllowOutOfStockOrders)))
            ) == inStock.Value);
    }

    internal static IQueryable<ProductSpecificationAttribute> FilterableSpecifications(IQueryable<ProductSpecificationAttribute> mappings)
        => mappings.Where(x => x.AllowFiltering ?? x.SpecificationAttributeOption.SpecificationAttribute.AllowFiltering);

    // One predicate per attribute: OR within a selected group, AND between groups.
    internal static IQueryable<Product> ApplySpecificationGroups(IQueryable<Product> source,
        IQueryable<ProductSpecificationAttribute> mappings, IEnumerable<int[]> groups)
    {
        foreach (var group in groups)
        {
            var ids = group;
            source = source.Where(p => mappings.Any(m => m.ProductId == p.Id && ids.Contains(m.SpecificationAttributeOptionId)));
        }
        return source;
    }

    // For multiple roots, the native path filter cannot express OR across paths. Preserve the strict
    // visible category scope and use the same path prefix semantics before server-side paging.
    internal static IQueryable<int> SelectedCategoryScope(IQueryable<Category> visible, int[] ids, bool includeDescendants)
    {
        var selected = visible.Where(x => ids.Contains(x.Id));
        return includeDescendants
            ? visible.Where(c => ids.Contains(c.Id) || (c.TreePath != null && selected.Any(s =>
                s.TreePath != null && s.TreePath != "" && c.TreePath.StartsWith(s.TreePath)))).Select(c => c.Id)
            : selected.Select(c => c.Id);
    }

    // SQL projection of the native TierPriceExtensions.FilterByStore / FilterForCustomer rules.
    // These native helpers operate on IEnumerable; use equivalent predicates before SQL paging.
    internal static IQueryable<TierPrice> EligibleTierPrices(IQueryable<TierPrice> tiers, int storeId, int[] roleIds) =>
        tiers.Where(x => x.Quantity > 1 && (x.StoreId == 0 || x.StoreId == storeId) &&
            (!x.CustomerRoleId.HasValue || roleIds.Contains(x.CustomerRoleId.Value)));

    internal static int[] ActiveRoleIds(Customer customer) => customer.CustomerRoleMappings
        .Where(x => x.CustomerRole != null && x.CustomerRole.Active).Select(x => x.CustomerRoleId).ToArray();

    /// <summary>Native logger for sanitized optional-query fallback diagnostics.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    // All callers that return deferred queries remain native. Only the three
    // bounded read operations use the optional candidate execution boundary.
    internal Task<IQueryable<Product>> SearchSourceAsync(ProductFilterRequest filter, CancellationToken ct, SearchSettings settings)
        => ComposeSearchSourceAsync(filter, ct, settings ?? new SearchSettings(), null);

    internal async Task<T> ExecuteSearchAsync<T>(ProductFilterRequest filter, CancellationToken ct, SearchSettings settings,
        Func<IQueryable<Product>, Task<T>> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        ct.ThrowIfCancellationRequested();
        settings ??= new SearchSettings();
        var term = filter.Search?.Trim();
        var candidates = !string.IsNullOrEmpty(term) && CanUseOptionalSearch()
            ? await StorefrontCandidateQuery.TryReadAsync(candidateSources, term, request.StoreId,
                work.WorkingLanguage.Id, settings.SearchMode, SearchFields(settings), ct)
            : null;

        async Task<T> ReadAsync(StorefrontSearchCandidate[] hits)
        {
            ct.ThrowIfCancellationRequested();
            var source = await ComposeSearchSourceAsync(filter, ct, settings, hits);
            return await read(source);
        }

        if (candidates == null)
            return await ReadAsync(null);

        return await ExecuteCandidateReadAsync(
            () => ReadAsync(candidates), () => ReadAsync(null), CanUseOptionalSearch,
            () => Logger.LogWarning("Optional catalog query failed; retrying the native scoped read once."), ct);
    }

    private bool CanUseOptionalSearch() =>
        db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer" &&
        db.Database.CurrentTransaction == null && System.Transactions.Transaction.Current == null;

    // Retry only the complete read, never a partially produced response or a
    // customer mutation. The native retry is outside the catch, so it cannot loop.
    internal static async Task<T> ExecuteCandidateReadAsync<T>(Func<Task<T>> candidateRead,
        Func<Task<T>> nativeRead, Func<bool> canRetry, Action onFallback, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            return await candidateRead();
        }
        catch (Exception ex) when (IsOptionalCompositionFailure(ex))
        {
            ct.ThrowIfCancellationRequested();
            if (!canRetry())
                throw;

            onFallback();
        }

        ct.ThrowIfCancellationRequested();
        return await nativeRead();
    }

    internal static bool IsOptionalCompositionFailure(Exception exception)
    {
        // SQL Server parser/translation, expression-complexity and parameter
        // limits. Do not retry connection, lock, timeout, permission or data errors.
        if (exception is SqlException sql)
        {
            return sql.Errors.Count > 0 && sql.Errors.Cast<SqlError>().All(x =>
                x.Number is 102 or 156 or 195 or 8623 or 8632 or 8003 or 8180 or 3621) &&
                sql.Errors.Cast<SqlError>().Any(x => x.Number is 102 or 156 or 195 or 8623 or 8632 or 8003);
        }

        // EF translation failures are InvalidOperationException, not DbException.
        // Match the native diagnostic resource rather than a localized message literal.
        if (exception is InvalidOperationException invalid &&
            invalid.Source is "Microsoft.EntityFrameworkCore" or "Microsoft.EntityFrameworkCore.Relational" or
                "Microsoft.EntityFrameworkCore.SqlServer")
        {
            const string marker = "__bonak_expression__";
            string template = Microsoft.EntityFrameworkCore.Diagnostics.CoreStrings.TranslationFailed(marker);
            int index = template.IndexOf(marker, StringComparison.Ordinal);
            return index > 0 && invalid.Message.StartsWith(template[..index], StringComparison.Ordinal);
        }

        return false;
    }

    private async Task<IQueryable<Product>> ComposeSearchSourceAsync(ProductFilterRequest filter, CancellationToken ct,
        SearchSettings settings, StorefrontSearchCandidate[] candidates)
    {
        var term = filter.Search?.Trim();
        var hasTerm = !string.IsNullOrEmpty(term);
        var normalized = CatalogText.UseNormalizedSearch(term);
        var fields = SearchFields(settings);
        var query = candidates == null && hasTerm && !normalized
            ? new CatalogSearchQuery(fields, term, settings.SearchMode)
            : new CatalogSearchQuery();
        if (hasTerm) query.OriginatesFrom(CatalogSearchQuery.KnownOrigins.Search);
        query.VisibleOnly(request.Customer).HasStoreId(request.StoreId)
            .WithLanguage(work.WorkingLanguage).WithCurrency(work.WorkingCurrency);
        IQueryable<Product> scoped = StorefrontScope.Products(db, request.Customer, request.StoreId, forSearch: hasTerm).AsNoTracking();
        if (candidates != null)
            scoped = StorefrontCandidateQuery.Restrict(scoped, candidates);
        else if (normalized)
            scoped = CatalogText.ApplyNormalizedSearch(scoped, db.LocalizedProperties.AsNoTracking(), term,
                fields, settings.SearchMode, work.WorkingLanguage.Id);
        var categoryIds = filter.SelectedCategoryIds;
        if (categoryIds.Length > 0)
        {
            var visible = StorefrontScope.Categories(db, request.Customer, request.StoreId).AsNoTracking();
            var selected = await visible.Where(x => categoryIds.Contains(x.Id))
                .Select(x => new { x.Id, x.TreePath }).ToListAsync(ct);
            if (selected.Count != categoryIds.Length)
                return db.Set<Product>().AsNoTracking().Where(x => false);

            // Keep the native single-root filter (including its relevance ordering) and direct multi-ID filter.
            var includeDescendants = catalogSettings.ShowProductsFromSubcategories;
            var ids = SelectedCategoryScope(visible, categoryIds, includeDescendants);
            scoped = scoped.Where(p => p.ProductCategories.Any(c => !c.IsSystemMapping && ids.Contains(c.CategoryId)));
            if (!includeDescendants)
                query.WithCategoryIds(null, categoryIds);
            else if (selected.Count == 1)
            {
                var category = selected[0];
                if (!string.IsNullOrEmpty(category.TreePath))
                    query.WithCategoryTreePath(category.TreePath, null);
                else
                    query.WithCategoryIds(null, category.Id);
            }
        }
        var brandIds = filter.SelectedBrandIds;
        if (brandIds.Length > 0)
        {
            if (await StorefrontScope.Brands(db, request.Customer, request.StoreId)
                .CountAsync(x => brandIds.Contains(x.Id), ct) != brandIds.Length)
                return db.Set<Product>().AsNoTracking().Where(x => false);
            query.WithManufacturerIds(null, brandIds);
        }
        if (filter.IsFeatured.HasValue)
        {
            var visibleCategories = StorefrontScope.Categories(db, request.Customer, request.StoreId).Select(x => x.Id);
            var visibleBrands = StorefrontScope.Brands(db, request.Customer, request.StoreId).Select(x => x.Id);
            var featured = ProductCatalogData.FeaturedProductIds(db.Set<ProductCategory>().AsNoTracking(),
                db.Set<ProductManufacturer>().AsNoTracking(), visibleCategories, visibleBrands);
            scoped = scoped.Where(x => featured.Contains(x.Id) == filter.IsFeatured.Value);
        }
        var optionIds = filter.SelectedSpecificationOptionIds;
        if (optionIds.Length > 0)
        {
            var groups = await db.Set<SpecificationAttributeOption>().AsNoTracking()
                .Where(x => optionIds.Contains(x.Id))
                .Select(x => new { x.Id, x.SpecificationAttributeId }).ToListAsync(ct);
            if (groups.Count != optionIds.Length)
                return scoped.Where(x => false);
            var mappings = FilterableSpecifications(db.Set<ProductSpecificationAttribute>().AsNoTracking());
            scoped = ApplySpecificationGroups(scoped, mappings, groups.GroupBy(x => x.SpecificationAttributeId)
                .Select(g => g.Select(x => x.Id).ToArray()));
        }
        if (filter.HasTierPrice.HasValue)
        {
            var eligible = EligibleTierPrices(db.Set<TierPrice>().AsNoTracking(), request.StoreId, ActiveRoleIds(request.Customer))
                .Select(x => x.ProductId);
            scoped = scoped.Where(x => (x.HasTierPrices && eligible.Contains(x.Id)) == filter.HasTierPrice.Value);
        }
        if (filter.HasDiscount.HasValue) query.HasDiscount(filter.HasDiscount.Value);
        if (filter.ShowOnHomePage.HasValue) query.HomePageProductsOnly(filter.ShowOnHomePage.Value);
        if (hasTerm && (filter is not ProductSearchRequest sorted || sorted.Sort == CatalogSort.Initial))
            query.SortBy(ProductSortingEnum.Relevance);

        // Native LINQ visitors, scope and filters remain authoritative. Candidate
        // IDs are a text-match restriction only; they never authorize a product.
        var source = search.PrepareQuery(query, scoped);
        source = ApplyStockFilter(source, EffectiveStockFilter(filter, settings));
        source = ApplyCatalogPriceAndSort(source, filter, DateTime.UtcNow, currencies, work.WorkingCurrency);

        // Do not override native explicit ordering, featured category/brand
        // ordering or homepage order. Rank only ordinary relevance requests.
        if (candidates != null && StorefrontCandidateQuery.UseRelevance(filter, settings))
            source = StorefrontCandidateQuery.Rank(source, candidates);

        return source;
    }

    internal static IQueryable<Product> ApplyCatalogPriceAndSort(IQueryable<Product> source, ProductFilterRequest filter, DateTime now,
        ICurrencyService currencies = null, Currency displayCurrency = null)
    {
        var sort = (filter as ProductSearchRequest)?.Sort ?? CatalogSort.Initial;
        // Catalog price (base currency, before customer-specific taxes/discounts), not a checkout quote.
        // Keep decimal precision and use a single timestamp for the range and price order.
        if (filter.MinPrice.HasValue || filter.MaxPrice.HasValue ||
            sort is CatalogSort.PriceAsc or CatalogSort.PriceDesc)
        {
            // Do not reveal catalog prices for products whose prices are intentionally unavailable.
            // Price bounds exclude those rows, but sorting alone preserves them at the end.
            var priced = source.Select(x => new { Product = x,
                Price = x.CallForPrice || x.CustomerEntersPrice ? (decimal?)null :
                    (x.SpecialPrice.HasValue &&
                    (!x.SpecialPriceStartDateTimeUtc.HasValue || x.SpecialPriceStartDateTimeUtc.Value <= now) &&
                    (!x.SpecialPriceEndDateTimeUtc.HasValue || x.SpecialPriceEndDateTimeUtc.Value >= now)
                    ? x.SpecialPrice.Value : x.Price) });
            // Convert input once before constructing SQL. The stored prices and their sort order stay in base currency.
            var minPrice = filter.MinPrice;
            var maxPrice = filter.MaxPrice;
            if (currencies != null && displayCurrency != null)
            {
                minPrice = ConvertBoundToBase(currencies, displayCurrency, minPrice);
                maxPrice = ConvertBoundToBase(currencies, displayCurrency, maxPrice);
            }
            if (minPrice.HasValue) priced = priced.Where(x => x.Price.HasValue && x.Price.Value >= minPrice.Value);
            if (maxPrice.HasValue) priced = priced.Where(x => x.Price.HasValue && x.Price.Value <= maxPrice.Value);
            if (sort == CatalogSort.PriceAsc)
                return priced.OrderBy(x => !x.Price.HasValue).ThenBy(x => x.Price).ThenBy(x => x.Product.Id).Select(x => x.Product);
            if (sort == CatalogSort.PriceDesc)
                return priced.OrderBy(x => !x.Price.HasValue).ThenByDescending(x => x.Price).ThenBy(x => x.Product.Id).Select(x => x.Product);
            source = priced.Select(x => x.Product);
        }

        // Stable tie-breaking prevents duplicates/skipped products between pages with equal sort values.
        return sort switch
        {
            CatalogSort.NameAsc => source.OrderBy(x => x.Name).ThenBy(x => x.Id),
            CatalogSort.NameDesc => source.OrderByDescending(x => x.Name).ThenBy(x => x.Id),
            CatalogSort.Newest => source.OrderByDescending(x => x.CreatedOnUtc).ThenBy(x => x.Id),
            CatalogSort.Initial when filter.ShowOnHomePage == true => source.OrderBy(x => x.HomePageDisplayOrder).ThenBy(x => x.Id),
            _ => source
        };
    }

    internal static decimal? ConvertBoundToBase(ICurrencyService currencies, Currency displayCurrency, decimal? amount)
    {
        if (!amount.HasValue) return null;
        try
        {
            return currencies.ConvertToPrimaryCurrency(new Money(amount.Value, displayCurrency)).Amount;
        }
        catch (OverflowException)
        {
            // Bounds are nonnegative. Values above decimal.MaxValue cannot match any stored minimum.
            return decimal.MaxValue;
        }
    }

    internal static CatalogPriceRangeDto ConvertRangeToDisplay(ICurrencyService currencies, Currency displayCurrency, CatalogPriceRangeDto range)
        => range == null ? null : new CatalogPriceRangeDto(
            currencies.ConvertFromPrimaryCurrency(range.Min, displayCurrency).Amount,
            currencies.ConvertFromPrimaryCurrency(range.Max, displayCurrency).Amount,
            displayCurrency.CurrencyCode);

    // Conjunctive facets: same visible result set and filters as the list, independent of page.
    // Counts are direct product mappings, not a recursive sum of descendants.
    public Task<CatalogFacetsDto> FacetsAsync(ProductFacetsRequest filter, CancellationToken ct, SearchSettings settings = null,
        string priceCurrencyCode = null)
        => ExecuteSearchAsync(filter.ToSearchRequest(), ct, settings, source => ReadFacetsAsync(source, priceCurrencyCode, ct));

    private async Task<CatalogFacetsDto> ReadFacetsAsync(IQueryable<Product> source, string priceCurrencyCode, CancellationToken ct)
    {
        const int limit = 50;
        var products = source.Select(x => x.Id).Distinct();
        var (categoryItems, brandItems, categoriesTruncated, brandsTruncated, languageId) = await CategoryAndBrandFacetsAsync(products, limit, ct);
        var (specifications, specificationsTruncated) = await SpecificationFacetsAsync(products, limit, languageId, ct);
        var matched = db.Set<Product>().AsNoTracking().Where(x => products.Contains(x.Id));
        var total = await matched.CountAsync(ct);
        var inStock = await ApplyStockFilter(matched, true).CountAsync(ct);
        var range = await PriceRangeAsync(matched, total, priceCurrencyCode, ct);
        return new(total, categoryItems, brandItems, categoriesTruncated, brandsTruncated)
        {
            Availability = new(inStock, total - inStock),
            PriceRange = range,
            Specifications = specifications,
            SpecificationsTruncated = specificationsTruncated
        };
    }


    private async Task<(CatalogFacetValueDto[] Categories, CatalogFacetValueDto[] Brands,
        bool CategoriesTruncated, bool BrandsTruncated, int LanguageId)> CategoryAndBrandFacetsAsync(
        IQueryable<int> products, int limit, CancellationToken ct)
    {
        var visibleCategories = StorefrontScope.Categories(db, request.Customer, request.StoreId);
        var visibleBrands = StorefrontScope.Brands(db, request.Customer, request.StoreId);
        var categoryCounts = db.Set<ProductCategory>().AsNoTracking()
            .Where(x => products.Contains(x.ProductId) && !x.IsSystemMapping)
            .Select(x => new { Id = x.CategoryId, x.ProductId }).Distinct()
            .GroupBy(x => x.Id).Select(g => new { Id = g.Key, Count = g.Count() });
        var brandCounts = db.Set<ProductManufacturer>().AsNoTracking()
            .Where(x => products.Contains(x.ProductId))
            .Select(x => new { Id = x.ManufacturerId, x.ProductId }).Distinct()
            .GroupBy(x => x.Id).Select(g => new { Id = g.Key, Count = g.Count() });
        var categories = await (from count in categoryCounts
            join category in visibleCategories on count.Id equals category.Id
            orderby count.Count descending, category.Id
            select new CatalogFacetValueDto(category.Id, category.Name, count.Count))
            .Take(limit + 1).ToListAsync(ct);
        var brands = await (from count in brandCounts
            join brand in visibleBrands on count.Id equals brand.Id
            orderby count.Count descending, brand.Id
            select new CatalogFacetValueDto(brand.Id, brand.Name, count.Count))
            .Take(limit + 1).ToListAsync(ct);
        var categoryItems = categories.Take(limit).ToArray();
        var brandItems = brands.Take(limit).ToArray();
        var categoryIds = categoryItems.Select(x => x.Id).ToArray();
        var brandIds = brandItems.Select(x => x.Id).ToArray();
        var languageId = work.WorkingLanguage.Id;
        var translations = await db.LocalizedProperties.AsNoTracking()
            .Where(x => x.LanguageId == languageId && x.LocaleKey == "Name" &&
                ((x.LocaleKeyGroup == nameof(Category) && categoryIds.Contains(x.EntityId)) ||
                 (x.LocaleKeyGroup == nameof(Manufacturer) && brandIds.Contains(x.EntityId))))
            .OrderBy(x => x.Id).Select(x => new { x.LocaleKeyGroup, x.EntityId, x.LocaleValue }).ToListAsync(ct);
        var labels = translations.GroupBy(x => (x.LocaleKeyGroup, x.EntityId))
            .ToDictionary(x => x.Key, x => x.Select(y => y.LocaleValue).FirstOrDefault(y => !string.IsNullOrWhiteSpace(y)));
        CatalogFacetValueDto Localize(CatalogFacetValueDto item, string entity) =>
            labels.TryGetValue((entity, item.Id), out var label) && !string.IsNullOrWhiteSpace(label)
                ? item with { Name = label } : item;
        return (categoryItems.Select(x => Localize(x, nameof(Category))).ToArray(),
            brandItems.Select(x => Localize(x, nameof(Manufacturer))).ToArray(), categories.Count > limit, brands.Count > limit, languageId);
    }

    private async Task<(SpecificationFacetDto[] Items, bool Truncated)> SpecificationFacetsAsync(
        IQueryable<int> products, int limit, int languageId, CancellationToken ct)
    {
        // Bound option counts across all matching visible products; no per-product queries.
        var specificationCounts = await FilterableSpecifications(db.Set<ProductSpecificationAttribute>().AsNoTracking())
            .Where(x => products.Contains(x.ProductId))
            .Select(x => new
            {
                x.ProductId, OptionId = x.SpecificationAttributeOptionId,
                AttributeId = x.SpecificationAttributeOption.SpecificationAttributeId,
                AttributeName = x.SpecificationAttributeOption.SpecificationAttribute.Name,
                OptionName = x.SpecificationAttributeOption.Name
            }).Distinct()
            .GroupBy(x => new { x.OptionId, x.AttributeId, x.AttributeName, x.OptionName })
            .Select(g => new { g.Key.OptionId, g.Key.AttributeId, g.Key.AttributeName, g.Key.OptionName, Count = g.Count() })
            .OrderByDescending(x => x.Count).ThenBy(x => x.OptionId).Take(limit + 1).ToListAsync(ct);
        var specRows = specificationCounts.Take(limit).ToArray();
        var attributeLabels = await CatalogLocalization.LoadAsync(db, specRows.Select(x => x.AttributeId).Distinct().ToArray(),
            languageId, nameof(SpecificationAttribute), [nameof(SpecificationAttribute.Name)], ct);
        var optionLabels = await CatalogLocalization.LoadAsync(db, specRows.Select(x => x.OptionId).ToArray(),
            languageId, nameof(SpecificationAttributeOption), [nameof(SpecificationAttributeOption.Name)], ct);
        var specifications = specRows.GroupBy(x => x.AttributeId).Select(g => new SpecificationFacetDto(g.Key,
            CatalogLocalization.ValueOrFallback(attributeLabels, g.Key, nameof(SpecificationAttribute.Name), g.First().AttributeName),
            g.Select(x => new CatalogFacetValueDto(x.OptionId,
                CatalogLocalization.ValueOrFallback(optionLabels, x.OptionId, nameof(SpecificationAttributeOption.Name), x.OptionName), x.Count)).ToArray()
        )).ToArray();
        return (specifications, specificationCounts.Count > limit);
    }

    private async Task<CatalogPriceRangeDto> PriceRangeAsync(IQueryable<Product> matched, int total,
        string priceCurrencyCode, CancellationToken ct)
    {
        CatalogPriceRangeDto range = null;
        if (priceCurrencyCode != null && total > 0)
        {
            var now = DateTime.UtcNow;
            var pricesQuery = matched.Where(x => !x.CallForPrice && !x.CustomerEntersPrice)
                .Select(x => x.SpecialPrice.HasValue &&
                    (!x.SpecialPriceStartDateTimeUtc.HasValue || x.SpecialPriceStartDateTimeUtc.Value <= now) &&
                    (!x.SpecialPriceEndDateTimeUtc.HasValue || x.SpecialPriceEndDateTimeUtc.Value >= now)
                    ? x.SpecialPrice.Value : x.Price);
            range = await pricesQuery.GroupBy(x => 1)
                .Select(g => new CatalogPriceRangeDto(g.Min(), g.Max(), priceCurrencyCode)).FirstOrDefaultAsync(ct);
            range = ConvertRangeToDisplay(currencies, work.WorkingCurrency, range);
        }
        return range;
    }
}
