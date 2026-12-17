using Microsoft.EntityFrameworkCore;
using BonakMarket.Collections;
using BonakMarket.Core;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Brands;
using BonakMarket.Core.Catalog;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Catalog.Search;
using BonakMarket.Core.Common;
using BonakMarket.Core.Catalog.Pricing;
using BonakMarket.Core.Checkout.Cart;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Content.Media;
using BonakMarket.Core.Data;
using BonakMarket.Core.Security;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

public sealed class CatalogFacade(SmartDbContext db, IPriceCalculationService prices,
    IMediaService media, IPermissionService permissions, StorefrontRequestContext request,
    IProductAttributeMaterializer attributes, IShoppingCartValidator validator,
    ProductCatalogQueries queries, ProductCatalogMapper mapper, CatalogQueries catalogQueries, MediaSettings mediaSettings)
{

    public Task<bool> CanDisplayPriceAsync() => mapper.CanDisplayPriceAsync();

    public async Task<PageDto<ProductDto>> SearchAsync(ProductSearchRequest filter, CancellationToken ct, SearchSettings settings = null)
    {
        if (filter.Sort is CatalogSort.DiscountDesc or CatalogSort.ProfitMarginDesc)
        {
            var candidates = await queries.ExecuteSearchAsync(filter, ct, settings,
                source => source.OrderBy(x => x.Id).Take(StorefrontLimits.MaxPriceRankCandidates + 1).ToListAsync(ct));
            return await RankByNativePriceAsync(candidates, filter, ct);
        }

        var page = await queries.ExecuteSearchAsync(filter, ct, settings, async source =>
        {
            if (filter.Sort == CatalogSort.BestSellers)
            {
                var orders = CatalogPurchaseRanking.EligibleOrders(db.Set<Order>().AsNoTracking(), request.StoreId,
                    DateTime.UtcNow.AddDays(-90));
                source = CatalogPurchaseRanking.BestSellers(source, CatalogPurchaseRanking.Items(db.Set<OrderItem>().AsNoTracking(), orders));
            }

            return await source.ToPagedList(filter.Page - 1, filter.PageSize).LoadAsync(cancelToken: ct);
        });

        // Price, media and business mapping are not part of the retry boundary.
        return NativePaging.Map(page, await mapper.MapAsync(page.ToList(), filter.IncludePrice, ct: ct));
    }

    // Native price calculations can depend on the customer, discounts, tiers, currency and tax.
    // Rank the entire bounded result set before paging, never a single database page.
    private async Task<PageDto<ProductDto>> RankByNativePriceAsync(List<Product> candidates, ProductSearchRequest filter, CancellationToken ct)
    {
        if (candidates.Count > StorefrontLimits.MaxPriceRankCandidates)
            return null;

        var ranked = new List<ProductDto>(candidates.Count);
        foreach (var batch in candidates.Chunk(StorefrontLimits.MaxPageSize))
        {
            ct.ThrowIfCancellationRequested();
            ranked.AddRange(await mapper.MapAsync(batch, true, includeImages: false, ct: ct));
        }

        var page = RankByPrice(ranked, filter.Sort).ToPagedList(filter.Page - 1, filter.PageSize);
        var items = page.ToList();
        await mapper.SetImagesAsync(items, mediaSettings.ProductThumbPictureSize, ct);
        if (!filter.IncludePrice)
        {
            foreach (var item in items)
            {
                item.Price = null;
                item.ConsumerPrice = null;
                item.ConsumerPriceCurrencyCode = null;
                item.ProfitMarginPercentage = null;
            }
        }
        return NativePaging.Map(page, items);
    }

    internal static IOrderedEnumerable<ProductDto> RankByPrice(IEnumerable<ProductDto> items, CatalogSort sort) =>
        items.OrderByDescending(x => sort == CatalogSort.DiscountDesc ? x.Price?.DiscountPercentage : x.ProfitMarginPercentage)
            .ThenBy(x => x.Id);

    public async Task<PageDto<ProductDto>> FrequentlyPurchasedAsync(ProductFilterRequest filter, CancellationToken ct, SearchSettings settings = null)
    {
        var orders = CatalogPurchaseRanking.EligibleOrders(StorefrontScope.Orders(db, request.Customer, request.StoreId)
            .AsNoTracking(), request.StoreId, DateTime.UtcNow.AddDays(-365));
        var products = await queries.SearchSourceAsync(filter, ct, settings);
        var source = CatalogPurchaseRanking.FrequentlyPurchased(products,
            CatalogPurchaseRanking.Items(db.Set<OrderItem>().AsNoTracking(), orders));
        return await source.PageAsync(filter, items => mapper.MapAsync(items, filter.IncludePrice, ct: ct), ct);
    }

    internal static (bool Enabled, int MinimumTermLength, int Limit) InstantSearchPolicy(
        InstantSearchRequest filter, SearchSettings settings)
    {
        var limit = Math.Min(filter.Limit ?? StorefrontLimits.MaxSuggestions, Math.Clamp(settings.InstantSearchNumberOfProducts, 0, StorefrontLimits.MaxSuggestions));
        return (settings.InstantSearchEnabled && limit > 0, Math.Clamp(settings.InstantSearchTermMinLength, 1, StorefrontLimits.MaxSearchLength), limit);
    }

    public async Task<InstantSearchDto> InstantSearchAsync(InstantSearchRequest filter, SearchSettings settings, CancellationToken ct)
    {
        var term = filter.Search?.Trim() ?? string.Empty;
        var (enabled, minimum, limit) = InstantSearchPolicy(filter, settings);
        if (!enabled || term.Length < minimum)
            return new(term, enabled, minimum, limit, false, Array.Empty<InstantSearchProductDto>());

        // Use exactly the same term, search settings, visibility and availability as the full results.
        var products = await queries.ExecuteSearchAsync(new ProductSearchRequest { Search = term }, ct, settings,
            source => source.Take(limit + 1).ToListAsync(ct));
        var hasMore = products.Count > limit;
        if (hasMore) products.RemoveAt(limit);

        var mapped = await mapper.MapAsync(products, false, includeImages: settings.ShowProductImagesInInstantSearch,
            imageSize: mediaSettings.ProductThumbPictureSizeOnProductDetailsPage, ct: ct, includePurchaseInfo: false);
        var items = mapped.Select(x => new InstantSearchProductDto(x.Id, x.Name,
            x.Sku, x.MediaFileId, x.ImageUrl)).ToArray();

        // The existing localized, scoped catalog queries remain the source of truth for both collections.
        var categories = await catalogQueries.CategoriesAsync(new CategorySearchRequest { Search = term, PageSize = limit }, ct);
        var brands = await catalogQueries.BrandsAsync(new BrandSearchRequest { Search = term, PageSize = limit }, ct);
        return new(term, enabled, minimum, limit, hasMore, items)
        {
            Categories = categories.Items,
            Brands = brands.Items,
            HasMoreCategories = categories.HasNextPage,
            HasMoreBrands = brands.HasNextPage
        };
    }

    public Task<CatalogFacetsDto> FacetsAsync(ProductFacetsRequest filter, CancellationToken ct,
        SearchSettings settings = null, string priceCurrencyCode = null) =>
        queries.FacetsAsync(filter, ct, settings, priceCurrencyCode);

    public async Task<ProductDto> FindAsync(int id, CancellationToken ct)
    {
        var product = await StorefrontScope.Products(db, request.Customer, request.StoreId, forDetail: true)
            .AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (product == null) return null;
        return (await mapper.MapAsync(new[] { product }, true, false, ct: ct))[0];
    }

    /// <summary>Returns configured related products, or null if the source is not visible.</summary>
    public async Task<List<ProductDto>> RelatedAsync(int id, int limit, CancellationToken ct)
    {
        var source = StorefrontScope.Products(db, request.Customer, request.StoreId, forDetail: true);
        if (!await source.AnyAsync(x => x.Id == id, ct))
        {
            return null;
        }

        var visible = StorefrontScope.Products(db, request.Customer, request.StoreId).AsNoTracking();
        var relations = db.Set<RelatedProduct>().AsNoTracking().ApplyProductId1Filter(id);
        var products = await ProductRecommendationQueries.Related(visible, relations, id)
            .Take(Math.Clamp(limit, 1, StorefrontLimits.MaxPageSize)).ToListAsync(ct);
        return await mapper.MapAsync(products, true, ct: ct);
    }

    /// <summary>Returns visible cross-sells for active cart items, excluding all products already in the cart.</summary>
    public async Task<List<ProductDto>> CrossSellsAsync(IReadOnlyList<CartItemDto> cartItems, int limit, CancellationToken ct)
    {
        var activeIds = cartItems.Where(x => x.Active && x.ParentItemId == null)
            .Select(x => x.ProductId).Distinct().ToArray();
        if (limit <= 0 || activeIds.Length == 0)
        {
            return new List<ProductDto>();
        }

        var excludedIds = cartItems.Select(x => x.ProductId).Distinct().ToArray();
        var sourceIds = StorefrontScope.Products(db, request.Customer, request.StoreId, forDetail: true)
            .Where(x => activeIds.Contains(x.Id)).Select(x => x.Id);
        var visible = StorefrontScope.Products(db, request.Customer, request.StoreId).AsNoTracking();
        var products = await ProductRecommendationQueries.CrossSells(visible,
                db.Set<CrossSellProduct>().AsNoTracking(), sourceIds, excludedIds)
            .Take(Math.Min(limit, StorefrontLimits.MaxPageSize)).ToListAsync(ct);
        return await mapper.MapAsync(products, true, ct: ct);
    }

    public async Task<ProductDetailDto> DetailAsync(int id, CancellationToken ct)
    {
        var product = await StorefrontScope.Products(db, request.Customer, request.StoreId, forDetail: true)
            .AsNoTracking().Include(x => x.ProductVariantAttributes).ThenInclude(x => x.ProductAttribute)
            .Include(x => x.ProductVariantAttributes).ThenInclude(x => x.ProductVariantAttributeValues)
            .AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (product == null) return null;

        var wholesaleSettings = await mapper.LoadWholesaleSettingsAsync();
        var summary = (await mapper.MapAsync(new[] { product }, true, false, includeImages: false, ct: ct, wholesaleSettings: wholesaleSettings))[0];
        var imageIds = await db.Set<ProductMediaFile>().AsNoTracking()
            .Where(x => x.ProductId == id && !x.MediaFile.Deleted && !x.MediaFile.Hidden && !x.MediaFile.IsTransient)
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id).Select(x => x.MediaFileId).ToListAsync(ct);
        var imageSize = mediaSettings.ProductDetailsPictureSize;
        var imageUrls = await CatalogMedia.ProductImagesAsync(media, imageIds.Select(x => (int?)x), imageSize, mediaSettings, ct);
        var images = imageIds.Distinct().Where(imageUrls.ContainsKey)
            .Select(imageId => imageUrls[imageId]).ToList();
        var mainPicture = imageIds.Take(1).ToDictionary(_ => id, imageId => imageId);
        mapper.ApplyImages(new[] { summary }, mainPicture, imageUrls, imageSize);

        var specifications = await db.Set<ProductSpecificationAttribute>().AsNoTracking()
            .Where(x => x.ProductId == id &&
                (x.ShowOnProductPage ?? x.SpecificationAttributeOption.SpecificationAttribute.ShowOnProductPage))
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id)
            .Select(x => new ProductSpecificationDto(x.SpecificationAttributeOption.SpecificationAttributeId,
                x.SpecificationAttributeOption.SpecificationAttribute.Name, x.SpecificationAttributeOptionId,
                x.SpecificationAttributeOption.Name)).ToListAsync(ct);

        var supported = ProductSelection.UnsupportedCode(product) == null && summary.MaximumQuantity >= summary.MinimumQuantity;
        var priceAllowed = await CanDisplayPriceAsync();
        var registered = request.Customer.IsRegistered();
        var canWishlist = registered && supported && !product.DisableWishlistButton &&
            await permissions.AuthorizeAsync(StorefrontPermissions.Wishlist, request.Customer) &&
            await permissions.AuthorizeAsync(Permissions.Cart.AccessWishlist, request.Customer);

        return ProductCatalogMapper.MapDetail(product, summary, images, specifications,
            new ProductCapabilitiesDto(supported && priceAllowed, summary.CanAddToCart, canWishlist));
    }

    public async Task<(int Status, string Code, ProductQuoteDto Quote)> QuoteAsync(int id, ProductQuoteRequest input, CancellationToken ct)
    {
        // Tracked product is required by native attribute validation. Never save this hypothetical item.
        var product = await StorefrontScope.Products(db, request.Customer, request.StoreId, forDetail: true)
            .Include(x => x.ProductVariantAttributes).ThenInclude(x => x.ProductVariantAttributeValues)
            .AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (product == null) return (404, "product_not_found", null);
        if (!await CanDisplayPriceAsync()) return (403, "price_access_denied", null);
        var selection = await ProductSelection.CreateAsync(product, input.Variants, attributes);
        if (selection.Status == 400) return (400, selection.Code, null);
        if (selection.Status != 200)
            return (200, null, new(id, input.Quantity, false, selection.Code, null,
                selection.Warnings ?? [], true));

        var item = new ShoppingCartItem
        {
            Product = product, ProductId = id, Customer = request.Customer, CustomerId = request.Customer.Id,
            StoreId = request.StoreId, Quantity = input.Quantity, ShoppingCartType = ShoppingCartType.ShoppingCart,
            RawAttributes = selection.Selection.AsJson()
        };
        var ctx = new AddToCartContext
        {
            Customer = request.Customer, Product = product, StoreId = request.StoreId,
            CartType = ShoppingCartType.ShoppingCart, Quantity = input.Quantity, RawAttributes = item.RawAttributes
        };

        // Quote validates this selection in isolation, not the existing cart or dependent products.
        // Native cart writes remain the final authority for aggregate stock, quantity and permissions.
        var valid = await validator.ValidateAddToCartItemAsync(ctx, item, Array.Empty<OrganizedShoppingCartItem>());
        if (!valid)
            return (200, null, new(id, input.Quantity, false, "product_validation_failed", null,
                ctx.Warnings, true));

        var options = prices.CreateDefaultOptions(false, request.Customer);
        options.ApplyPreselectedAttributes = false;
        var calculation = await prices.CreateCalculationContextAsync(new OrganizedShoppingCartItem(item), options);
        var (unit, subtotal) = await prices.CalculateSubtotalAsync(calculation);
        return (200, null, new(id, input.Quantity, true, null,
            new ProductQuotePricingDto(unit.FinalPrice.Currency.CurrencyCode, unit.FinalPrice.Amount,
                unit.RegularPrice?.Amount, subtotal.FinalPrice.Amount, subtotal.DiscountAmount.Amount, options.TaxInclusive),
            Array.Empty<string>(), true));
    }

}
