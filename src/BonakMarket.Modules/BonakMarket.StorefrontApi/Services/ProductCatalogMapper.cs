using Microsoft.EntityFrameworkCore;
using Autofac;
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
using BonakMarket.Core.Configuration;
using BonakMarket.StorefrontApi.Configuration;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Content.Media;
using BonakMarket.Core.Data;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

public sealed class ProductCatalogMapper(SmartDbContext db, IPriceCalculationService prices,
    IMediaService media, IPermissionService permissions, IWorkContext work, IStoreContext stores,
    IComponentContext components, StorefrontRequestContext request, ProductCatalogData data, CatalogSettings catalogSettings,
    MediaSettings mediaSettings, ISettingFactory settingFactory = null)
{

    internal Task<WholesaleCardSettings> LoadWholesaleSettingsAsync() => settingFactory == null
        ? Task.FromResult(new WholesaleCardSettings())
        : settingFactory.LoadSettingsAsync<WholesaleCardSettings>(0);

    public Task<bool> CanDisplayPriceAsync() => permissions.AuthorizeAsync(Permissions.Catalog.DisplayPrice, request.Customer);

    internal async Task<List<ProductDto>> MapAsync(IList<Product> products, bool includePrice, bool forListing = true, bool includeImages = true,
        int? imageSize = null, CancellationToken ct = default, bool includePurchaseInfo = true,
        WholesaleCardSettings wholesaleSettings = null)
    {
        if (products.Count == 0) return new List<ProductDto>();
        var priceAllowed = (includePrice || includePurchaseInfo) && await CanDisplayPriceAsync();
        var allowed = includePrice && priceAllowed;
        var options = allowed ? prices.CreateDefaultOptions(forListing, request.Customer, batchContext:
            new ProductBatchContext(products, db, components, stores.CurrentStore, request.Customer,
                includeHidden: false, loadMainMediaOnly: true)) : null;
        var ids = products.Select(x => x.Id).ToArray();
        wholesaleSettings ??= includePurchaseInfo || allowed ? await LoadWholesaleSettingsAsync() : new WholesaleCardSettings();
        var metadata = await data.LoadPackageMetadataAsync(ids, wholesaleSettings.UnitsPerPackageSpecificationId, includePurchaseInfo, ct);
        var languageId = work.WorkingLanguage.Id;
        var translated = await CatalogLocalization.LoadAsync(db, ids, languageId, nameof(Product),
            [nameof(Product.Name), nameof(Product.ShortDescription)], ct);
        string Localized(int id, string key, string fallback) => CatalogLocalization.ValueOrFallback(translated, id, key, fallback);
        var purchase = includePurchaseInfo ? await data.LoadPurchaseDataAsync(products, ids, languageId, ct) : null;
        var featured = includePurchaseInfo ? await data.FeaturedProductsAsync(ids, ct) : new HashSet<int>();
        var tierProducts = includePurchaseInfo && priceAllowed
            ? await data.TierPriceProductsAsync(ids, ct) : new HashSet<int>();
        var items = new List<ProductDto>(products.Count);
        foreach (var product in products)
        {
            ct.ThrowIfCancellationRequested();
            var item = new ProductDto { Id = product.Id, Name = Localized(product.Id, nameof(Product.Name), product.Name),
                ShortDescription = Localized(product.Id, nameof(Product.ShortDescription), product.ShortDescription), Sku = product.Sku,
                ReviewCount = product.ApprovedTotalReviews,
                AverageRating = product.ApprovedTotalReviews > 0
                    ? Math.Round((decimal)product.ApprovedRatingSum / product.ApprovedTotalReviews, 2) : null };
            if (includePurchaseInfo)
            {
                var quantities = QuantityRules(product);
                var variant = purchase.VariantInfo.GetValueOrDefault(product.Id);
                var supported = ProductSelection.SupportsProduct(product) && !variant.UnsupportedRequired &&
                    quantities.Max >= quantities.Min;
                item.Availability = purchase.Sellable.Contains(product.Id) ? "available" : "out_of_stock";
                item.MinimumQuantity = quantities.Min;
                item.MaximumQuantity = quantities.Max;
                item.QuantityStep = Math.Max(1, product.QuantityStep);
                item.AllowedQuantities = quantities.Allowed;
                item.QuantityUnit = product.QuantityUnitId is int unitId && purchase.Units.TryGetValue(unitId, out var unit)
                    ? unit : purchase.DefaultUnit;
                item.UnitsPerPackage = WholesaleCardMetadata.PackageSize(metadata.GetValueOrDefault(product.Id));
                item.RequiresConfiguration = variant.HasVariants || !supported;
                var capacity = purchase.CombinationCapacity.GetValueOrDefault(product.Id);
                var minimumAvailable = product.ManageInventoryMethod switch
                {
                    ManageInventoryMethod.ManageStock => product.BackorderMode != BackorderMode.NoBackorders ||
                        product.StockQuantity >= quantities.Min,
                    ManageInventoryMethod.ManageStockByAttributes => capacity.Backorder || capacity.MaxStock >= quantities.Min,
                    _ => true
                };
                item.CanAddToCart = purchase.CanCart && supported && purchase.Sellable.Contains(product.Id) && minimumAvailable;
                item.HasDiscount = priceAllowed ? product.HasDiscountsApplied : null;
                item.HasTierPrice = priceAllowed ? product.HasTierPrices && tierProducts.Contains(product.Id) : null;
                item.IsFeatured = featured.Contains(product.Id);
                item.IsPreOrder = product.AvailableForPreOrder;
            }
            if (allowed && !product.CallForPrice && !product.CustomerEntersPrice &&
                item.MinimumQuantity > 0 && item.MinimumQuantity <= item.MaximumQuantity)
                item.Price = await Price(product, item.MinimumQuantity, options);
            // A grouped or configurable product may be priced using another child/variant unit.
            // Do not infer the per-item price until that sale unit is unambiguous.
            if (!item.RequiresConfiguration && product.ProductType == ProductType.SimpleProduct && item.Price?.RetailPrice is decimal retailPrice &&
                WholesaleCardMetadata.ConsumerPricePerItem(retailPrice, item.UnitsPerPackage, item.QuantityUnit?.Id,
                    wholesaleSettings.PackageQuantityUnitId) is decimal consumerPrice)
            {
                item.ConsumerPrice = consumerPrice;
                item.ConsumerPriceCurrencyCode = item.Price.CurrencyCode;
            }
            if (!item.RequiresConfiguration && product.ProductType == ProductType.SimpleProduct && item.Price != null)
                item.ProfitMarginPercentage = WholesaleCardMetadata.ProfitMarginPercentage(item.Price.RetailPrice, item.Price.FinalPrice);
            items.Add(item);
        }
        if (includeImages)
            await SetImagesAsync(items, imageSize ?? (forListing ? mediaSettings.ProductThumbPictureSize : mediaSettings.ProductDetailsPictureSize), ct);
        return items;
    }

    internal static ProductDetailDto MapDetail(Product product, ProductDto summary,
        IReadOnlyList<ProductImageDto> images, IReadOnlyList<ProductSpecificationDto> specifications, ProductCapabilitiesDto allowedActions)
    {
        return new ProductDetailDto
        {
            Id = summary.Id, Name = summary.Name, Sku = summary.Sku, ShortDescription = summary.ShortDescription,
            ImageUrl = summary.ImageUrl, MediaFileId = summary.MediaFileId, Price = summary.Price,
            ThumbnailUrl = summary.ThumbnailUrl, LargeImageUrl = summary.LargeImageUrl, OriginalImageUrl = summary.OriginalImageUrl,
            Availability = summary.Availability, MinimumQuantity = summary.MinimumQuantity, MaximumQuantity = summary.MaximumQuantity,
            QuantityStep = summary.QuantityStep, AllowedQuantities = summary.AllowedQuantities, QuantityUnit = summary.QuantityUnit,
            UnitsPerPackage = summary.UnitsPerPackage, ConsumerPrice = summary.ConsumerPrice,
            ConsumerPriceCurrencyCode = summary.ConsumerPriceCurrencyCode,
            RequiresConfiguration = summary.RequiresConfiguration, CanAddToCart = summary.CanAddToCart, HasDiscount = summary.HasDiscount,
            HasTierPrice = summary.HasTierPrice, IsFeatured = summary.IsFeatured, ProfitMarginPercentage = summary.ProfitMarginPercentage,
            FullDescriptionHtml = product.FullDescription, ProductTypeId = product.ProductTypeId,
            Images = images, Specifications = specifications,
            Variants = product.ProductVariantAttributes.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id)
                .Select(x => new ProductDetailVariantDto(x.Id, x.ProductAttribute.Name, x.AttributeControlTypeId,
                    x.IsRequired, x.TextPrompt, ProductSelection.SupportsControl(x.AttributeControlType),
                    x.ProductVariantAttributeValues.OrderBy(v => v.DisplayOrder).ThenBy(v => v.Id)
                        .Select(v => new ProductDetailVariantValueDto(v.Id, v.Name, v.IsPreSelected, v.Color)).ToList())).ToList(),
            PurchaseRules = new ProductPurchaseRulesDto(summary.MinimumQuantity, summary.MaximumQuantity, summary.QuantityStep,
                summary.AllowedQuantities, product.HideQuantityControl, summary.RequiresConfiguration),
            AllowedActions = allowedActions,
            RequiresShipping = product.IsShippingEnabled, IsPreOrder = product.AvailableForPreOrder,
            ReviewCount = summary.ReviewCount,
            AverageRating = summary.AverageRating
        };
    }

    // Used by ordinary pages and the native-price-ranked page; no media work for off-page candidates.
    internal async Task SetImagesAsync(IReadOnlyList<ProductDto> items, int imageSize, CancellationToken ct)
    {
        if (items.Count == 0) return;
        var ids = items.Select(x => x.Id).ToArray();
        var lookup = await CatalogMedia.MainPictureIdsAsync(db, ids, ct);
        var images = await CatalogMedia.ProductImagesAsync(media, lookup.Values.Select(x => (int?)x), imageSize, mediaSettings, ct);
        ApplyImages(items, lookup, images, imageSize);
    }

    internal void ApplyImages(IReadOnlyList<ProductDto> items, IReadOnlyDictionary<int, int> lookup,
        IReadOnlyDictionary<int, ProductImageDto> images, int imageSize)
        => ApplyProductImages(items, lookup, images, catalogSettings, media, imageSize);

    internal static void ApplyProductImages(IReadOnlyList<ProductDto> items, IReadOnlyDictionary<int, int> lookup,
        IReadOnlyDictionary<int, ProductImageDto> images, CatalogSettings settings, IMediaService media, int imageSize)
    {
        string fallbackUrl = null;
        foreach (var item in items)
        {
            if (lookup.TryGetValue(item.Id, out var picture) &&
                images.TryGetValue(picture, out var image) && !string.IsNullOrEmpty(image.Url))
            {
                item.MediaFileId = picture;
                item.ImageUrl = image.Url;
                item.ThumbnailUrl = image.ThumbnailUrl;
                item.LargeImageUrl = image.LargeImageUrl;
                item.OriginalImageUrl = image.OriginalImageUrl;
            }
            else
            {
                item.MediaFileId = null;
                item.ThumbnailUrl = null;
                item.LargeImageUrl = null;
                item.OriginalImageUrl = null;
                item.ImageUrl = settings.HideProductDefaultPictures
                    ? null
                    : (fallbackUrl ??= media.GetFallbackUrl(imageSize));
            }
        }
    }

    internal static (int Min, int Max, int[] Allowed) QuantityRules(Product product)
    {
        var raw = product.ParseAllowedQuantities();
        var min = Math.Max(1, raw.Length > 0 ? raw[0] : product.OrderMinimumQuantity);
        var max = Math.Min(StorefrontLimits.MaxQuantity, Math.Max(min, raw.Length > 0 ? raw[^1] : product.OrderMaximumQuantity));
        var allowed = raw.Where(q => q >= min && q <= max).Distinct().ToArray();
        // If there are explicit values, the first valid value is the actual minimum purchase.
        if (raw.Length > 0)
        {
            if (allowed.Length == 0) return (min, 0, allowed);
            min = allowed[0];
            max = allowed[^1];
        }
        return (min, max, allowed);
    }

    private async Task<PriceDto> Price(Product product, int quantity, PriceCalculationOptions options)
    {
        var result = await prices.CalculatePriceAsync(new PriceCalculationContext(product, quantity, options));
        return new PriceDto(product.Id, result.FinalPrice.Currency.CurrencyCode, result.FinalPrice.Amount,
            result.RegularPrice?.Amount, result.DiscountAmount.Amount)
        {
            PricingQuantity = quantity,
            RetailPrice = result.RetailPrice?.Amount,
            TaxInclusive = options.TaxInclusive,
            SavingPercentage = result.Saving.HasSaving ? Math.Round((decimal)result.Saving.SavingPercent, 2) : null,
            SavingAmount = result.Saving.HasSaving ? result.Saving.SavingAmount?.Amount : null,
            SavingReference = result.Saving.HasSaving ? (result.RegularPrice.HasValue ? "regular_price" : "retail_price") : null
        };
    }
}
