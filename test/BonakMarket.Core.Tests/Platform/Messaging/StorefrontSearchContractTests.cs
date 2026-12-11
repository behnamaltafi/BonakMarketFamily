using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using Moq;
using BonakMarket.Core.Catalog;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Content.Media;
using BonakMarket.Core.Content.Media.Imaging;
using BonakMarket.Core.Catalog.Search;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Catalog.Categories;
using BonakMarket.Core.Catalog.Pricing;
using BonakMarket.Core.Catalog.Attributes;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Search;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.StorefrontApi.Queries;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class StorefrontSearchContractTests
{
    [Test]
    public void Product_filter_validation_preserves_error_order_and_member_names()
    {
        var filter = new ProductFilterRequest
        {
            CategoryIds = new[] { 0 },
            BrandIds = new[] { -1 },
            SpecificationOptionIds = Enumerable.Repeat(1, StorefrontLimits.MaxCatalogFilterIds + 1).ToArray()
        };

        var errors = filter.Validate(new ValidationContext(filter)).ToArray();

        Assert.That(errors.Select(x => x.ErrorMessage), Is.EqualTo(new[]
        {
            "Invalid category IDs.", "Invalid brand IDs.", "Invalid specification option IDs."
        }));
        Assert.That(errors.SelectMany(x => x.MemberNames), Is.EqualTo(new[]
        {
            nameof(ProductFilterRequest.CategoryIds), nameof(ProductFilterRequest.BrandIds), nameof(ProductFilterRequest.SpecificationOptionIds)
        }));

        filter.CategoryIds = null;
        filter.BrandIds = Array.Empty<int>();
        filter.SpecificationOptionIds = Enumerable.Repeat(1, StorefrontLimits.MaxCatalogFilterIds).ToArray();
        Assert.That(filter.Validate(new ValidationContext(filter)), Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ProductImagesHonorNativeFallbackSetting(bool hideDefaultPictures)
    {
        const string realUrl = "/media/42/product.png";
        const string fallbackUrl = "/media/0/default-image.png";
        const int size = MediaSettings.ThumbnailSizeMd;
        var media = new Mock<IMediaService>(MockBehavior.Strict);
        media.Setup(x => x.GetUrl(null, It.Is<ProcessImageQuery>(q => q.MaxSize == size), null, true))
            .Returns(fallbackUrl);
        var products = new[] { new ProductDto { Id = 1 }, new ProductDto { Id = 2 },
            new ProductDto { Id = 3 }, new ProductDto { Id = 4 } };
        var pictures = new Dictionary<int, int> { [1] = 42, [3] = 43, [4] = 44 };
        var urls = new Dictionary<int, ProductImageDto>
        {
            [42] = new(42, realUrl) { ThumbnailUrl = "thumb", LargeImageUrl = "large", OriginalImageUrl = "original" },
            [44] = new(44, null)
        };

        ProductCatalogMapper.ApplyProductImages(products, pictures, urls,
            new CatalogSettings { HideProductDefaultPictures = hideDefaultPictures }, media.Object, size);

        Assert.That(products[0].MediaFileId, Is.EqualTo(42));
        Assert.That(products[0].ImageUrl, Is.EqualTo(realUrl));
        Assert.That(products[0].ThumbnailUrl, Is.EqualTo("thumb"));
        Assert.That(products[0].LargeImageUrl, Is.EqualTo("large"));
        Assert.That(products[0].OriginalImageUrl, Is.EqualTo("original"));
        foreach (var product in products.Skip(1))
        {
            Assert.That(product.MediaFileId, Is.Null);
            Assert.That(product.ImageUrl, Is.EqualTo(hideDefaultPictures ? null : fallbackUrl));
            Assert.That(product.ThumbnailUrl, Is.Null);
            Assert.That(product.LargeImageUrl, Is.Null);
            Assert.That(product.OriginalImageUrl, Is.Null);
        }

        media.Verify(x => x.GetUrl(null, It.IsAny<ProcessImageQuery>(), null, true),
            hideDefaultPictures ? Times.Never() : Times.Once());
    }

    [Test]
    public void ProductImagesDoNotGenerateFallbackWhenAllPicturesExist()
    {
        var media = new Mock<IMediaService>(MockBehavior.Strict);
        var product = new ProductDto { Id = 1 };

        ProductCatalogMapper.ApplyProductImages(new[] { product }, new Dictionary<int, int> { [1] = 42 },
            new Dictionary<int, ProductImageDto> { [42] = new(42, "/media/42/product.png") },
            new CatalogSettings(), media.Object, MediaSettings.ThumbnailSizeMd);

        Assert.That(product.MediaFileId, Is.EqualTo(42));
        Assert.That(product.ImageUrl, Is.EqualTo("/media/42/product.png"));
        media.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ProductImageVariantsReuseNativeUrlsAndLoadMetadataOnce()
    {
        var settings = new MediaSettings
        {
            ProductThumbPictureSize = 320,
            ProductThumbPictureSizeOnProductDetailsPage = 96,
            ProductDetailsPictureSize = 900
        };
        var media = new Mock<IMediaService>();
        var files = new List<MediaFileInfo>
        {
            new(new MediaFile { Id = 42, Name = "product.jpg" }, media.Object, null, "catalog"),
            new(new MediaFile { Id = 43, Name = "hidden.jpg", Hidden = true }, media.Object, null, "catalog"),
            new(new MediaFile { Id = 44, Name = "deleted.jpg", Deleted = true }, media.Object, null, "catalog"),
            new(new MediaFile { Id = 45, Name = "temporary.jpg", IsTransient = true }, media.Object, null, "catalog")
        };
        media.Setup(x => x.GetFilesByIdsAsync(It.Is<int[]>(ids => ids.SequenceEqual(new[] { 42, 43, 44, 45 })),
            MediaLoadFlags.AsNoTracking)).ReturnsAsync(files);
        media.Setup(x => x.GetUrl(It.IsAny<MediaFileInfo>(), It.IsAny<ProcessImageQuery>(), null, false))
            .Returns((MediaFileInfo file, ProcessImageQuery query, string host, bool fallback) =>
                query == null ? file.Path : $"{file.Path}?size={query.MaxSize}");

        var result = await CatalogMedia.ProductImagesAsync(media.Object, new int?[] { 42, 42, 43, 44, 45, null },
            settings.ProductThumbPictureSize, settings, CancellationToken.None);

        Assert.That(result.Keys, Is.EquivalentTo(new[] { 42 }));
        Assert.That(result[42].Url, Is.EqualTo("catalog/product.jpg?size=320"));
        Assert.That(result[42].ThumbnailUrl, Is.EqualTo("catalog/product.jpg?size=96"));
        Assert.That(result[42].LargeImageUrl, Is.EqualTo("catalog/product.jpg?size=900"));
        Assert.That(result[42].OriginalImageUrl, Is.EqualTo("catalog/product.jpg"));
        Assert.That(new[] { 320, 96, 900 }.All(settings.IsAllowedThumbnailSize), Is.True);
        media.Verify(x => x.GetFilesByIdsAsync(It.IsAny<int[]>(), MediaLoadFlags.AsNoTracking), Times.Once);
    }

    [TestCase(null, null, true)]
    [TestCase("rice", 1, true)]
    [TestCase("rice", 16, true)]
    [TestCase("rice", 0, false)]
    [TestCase("rice", 17, false)]
    public void ValidatesInstantSearchRequest(string search, int? limit, bool expected)
    {
        var request = new InstantSearchRequest { Search = search, Limit = limit };
        Assert.That(Validator.TryValidateObject(request, new ValidationContext(request),
            new List<ValidationResult>(), true), Is.EqualTo(expected));
    }

    [Test]
    public void RejectsOverlongTerm()
    {
        var request = new InstantSearchRequest { Search = new string('x', 201) };
        Assert.That(Validator.TryValidateObject(request, new ValidationContext(request),
            new List<ValidationResult>(), true), Is.False);
    }

    [TestCase(true, 10, null, 10, true)]
    [TestCase(true, 10, 3, 3, true)]
    [TestCase(true, 10, 16, 10, true)]
    [TestCase(true, 100, null, 16, true)]
    [TestCase(true, 0, null, 0, false)]
    [TestCase(false, 10, null, 10, false)]
    public void HonorsAdminLimitAndEnabledFlag(bool enabled, int configured, int? requested, int expectedLimit, bool expectedEnabled)
    {
        var result = CatalogFacade.InstantSearchPolicy(new InstantSearchRequest { Limit = requested },
            new SearchSettings { InstantSearchEnabled = enabled, InstantSearchNumberOfProducts = configured,
                InstantSearchTermMinLength = 3 });
        Assert.That(result.Limit, Is.EqualTo(expectedLimit));
        Assert.That(result.Enabled, Is.EqualTo(expectedEnabled));
        Assert.That(result.MinimumTermLength, Is.EqualTo(3));
    }

    [TestCase(nameof(CatalogController.Search), null)]
    [TestCase(nameof(CatalogController.InstantSearch), "suggestions")]
    [TestCase(nameof(CatalogController.Facets), "facets")]
    public void SearchRoutesArePublicCatalogGets(string methodName, string route)
    {
        var action = typeof(CatalogController).GetMethod(methodName);
        Assert.That(action.IsDefined(typeof(PublicCatalogAttribute), true), Is.True);
        Assert.That(typeof(CatalogController).GetCustomAttribute<RouteAttribute>().Template, Is.EqualTo("api/storefront/v1/products"));
        Assert.That(action.GetCustomAttributes<HttpGetAttribute>().Select(a => a.Template).ToArray(), Is.EqualTo(new[] { route }));
    }

    [Test]
    public void Display_currency_bounds_and_facets_use_native_conversion()
    {
        var rial = new Currency { Id = 1, CurrencyCode = "IRR", Rate = 1m };
        var toman = new Currency { Id = 2, CurrencyCode = "IRT", Rate = 0.1m };
        var service = new Mock<ICurrencyService>();
        service.SetupGet(x => x.PrimaryCurrency).Returns(rial);
        service.SetupGet(x => x.PrimaryExchangeCurrency).Returns(rial);
        var products = new[]
        {
            new Product { Id = 1, Price = 1000000m },
            new Product { Id = 2, Price = 1500001m },
            new Product { Id = 3, Price = 1500002m },
            new Product { Id = 4, Price = 1200000m, CallForPrice = true }
        }.AsQueryable();

        var filter = new ProductSearchRequest { MinPrice = 100000m, MaxPrice = 150000.1m,
            Sort = CatalogSort.PriceAsc };
        var ids = ProductCatalogQueries.ApplyCatalogPriceAndSort(products, filter, DateTime.UtcNow, service.Object, toman)
            .Select(x => x.Id).ToArray();
        Assert.That(ids, Is.EqualTo(new[] { 1, 2 }));

        var range = ProductCatalogQueries.ConvertRangeToDisplay(service.Object, toman,
            new CatalogPriceRangeDto(1000000m, 1500001m, "IRR"));
        Assert.That(range, Is.EqualTo(new CatalogPriceRangeDto(100000m, 150000.1m, "IRT")));
        Assert.That(ProductCatalogQueries.ConvertRangeToDisplay(service.Object, toman, null), Is.Null);

        Assert.That(ProductCatalogQueries.ApplyCatalogPriceAndSort(products, filter, DateTime.UtcNow), Is.Empty);
        filter.MinPrice = 1000000m;
        filter.MaxPrice = 1500001m;
        Assert.That(ProductCatalogQueries.ApplyCatalogPriceAndSort(products, filter, DateTime.UtcNow)
            .Select(x => x.Id), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public void Specification_filters_use_or_within_groups_and_and_across_groups()
    {
        var products = new[] { new Product { Id = 1 }, new Product { Id = 2 },
            new Product { Id = 3 }, new Product { Id = 4 } }.AsQueryable();
        var mappings = new[]
        {
            new ProductSpecificationAttribute { ProductId = 1, SpecificationAttributeOptionId = 11 },
            new ProductSpecificationAttribute { ProductId = 1, SpecificationAttributeOptionId = 21 },
            new ProductSpecificationAttribute { ProductId = 2, SpecificationAttributeOptionId = 12 },
            new ProductSpecificationAttribute { ProductId = 2, SpecificationAttributeOptionId = 21 },
            new ProductSpecificationAttribute { ProductId = 3, SpecificationAttributeOptionId = 11 },
            new ProductSpecificationAttribute { ProductId = 4, SpecificationAttributeOptionId = 21 }
        }.AsQueryable();
        var result = ProductCatalogQueries.ApplySpecificationGroups(products, mappings,
            new[] { new[] { 11, 12 }, new[] { 21 } });
        Assert.That(result.Select(x => x.Id), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public void Specification_mapping_override_controls_filterability()
    {
        var option = new SpecificationAttributeOption
        {
            SpecificationAttribute = new SpecificationAttribute { AllowFiltering = true }
        };
        var rows = new[]
        {
            new ProductSpecificationAttribute { Id = 1, AllowFiltering = null, SpecificationAttributeOption = option },
            new ProductSpecificationAttribute { Id = 2, AllowFiltering = false, SpecificationAttributeOption = option },
            new ProductSpecificationAttribute { Id = 3, AllowFiltering = true, SpecificationAttributeOption = option }
        }.AsQueryable();
        Assert.That(ProductCatalogQueries.FilterableSpecifications(rows).Select(x => x.Id), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(new ProductDto { Id = 37 }.ProductId, Is.EqualTo(37));
    }

    [Test]
    public void FacetsRequestContainsOnlySharedFilters()
    {
        Assert.That(typeof(ProductFacetsRequest).GetProperties().Select(x => x.Name), Is.EquivalentTo(
            new[] { "Search", "CategoryIds", "BrandIds", "HasTierPrice", "MinPrice", "MaxPrice", "InStock", "HasDiscount", "ShowOnHomePage", "IsFeatured", "SpecificationOptionIds" }));
        var filter = new ProductFacetsRequest { Search = "rice",
            CategoryIds = new[] { 4, 2 }, BrandIds = new[] { 8, 3 }, HasTierPrice = true,
            MinPrice = 10, MaxPrice = 20, InStock = false, HasDiscount = true, ShowOnHomePage = true, IsFeatured = true, SpecificationOptionIds = new[] { 9, 4 } };
        var mapped = filter.ToSearchRequest();
        Assert.That(mapped.Search, Is.EqualTo(filter.Search));
        Assert.That(mapped.CategoryIds, Is.EqualTo(filter.CategoryIds));
        Assert.That(mapped.BrandIds, Is.EqualTo(filter.BrandIds));
        Assert.That(mapped.SelectedCategoryIds, Is.EqualTo(new[] { 2, 4 }));
        Assert.That(mapped.SelectedBrandIds, Is.EqualTo(new[] { 3, 8 }));
        Assert.That(mapped.HasTierPrice, Is.True);
        Assert.That(mapped.RequiresPriceAccess, Is.True);
        Assert.That(mapped.MinPrice, Is.EqualTo(filter.MinPrice));
        Assert.That(mapped.MaxPrice, Is.EqualTo(filter.MaxPrice));
        Assert.That(mapped.InStock, Is.EqualTo(filter.InStock));
        Assert.That(mapped.HasDiscount, Is.EqualTo(filter.HasDiscount));
        Assert.That(mapped.ShowOnHomePage, Is.EqualTo(filter.ShowOnHomePage));
        Assert.That(mapped.IsFeatured, Is.True);
        Assert.That(mapped.SelectedSpecificationOptionIds, Is.EqualTo(new[] { 4, 9 }));
        Assert.That(mapped.IncludePrice, Is.False);
        Assert.That(mapped.Sort, Is.EqualTo(CatalogSort.Initial));
    }

    [Test]
    public void MultiSelectValidatesPositiveIdsAndBoundedLists()
    {
        var request = new ProductSearchRequest { CategoryIds = new[] { 2, 1, 2 },
            BrandIds = new[] { 3, 3, 4 } };
        Assert.That(request.SelectedCategoryIds, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(request.SelectedBrandIds, Is.EqualTo(new[] { 3, 4 }));
        Assert.That(Validator.TryValidateObject(request, new ValidationContext(request), new List<ValidationResult>(), true), Is.True);

        foreach (var invalid in new[] {
            new ProductSearchRequest { CategoryIds = new[] { 0, 1 } },
            new ProductSearchRequest { BrandIds = Enumerable.Range(1, 51).ToArray() },
            new ProductSearchRequest { CategoryIds = Enumerable.Repeat(1, 51).ToArray() } })
        {
            Assert.That(Validator.TryValidateObject(invalid, new ValidationContext(invalid), new List<ValidationResult>(), true), Is.False);
        }
        var invalidFacet = new ProductFacetsRequest { BrandIds = new[] { -1 } };
        Assert.That(Validator.TryValidateObject(invalidFacet, new ValidationContext(invalidFacet), new List<ValidationResult>(), true), Is.False);
    }

    [Test]
    public void CatalogFilterContractsUseOnlyArrayIds()
    {
        foreach (var type in new[] { typeof(ProductFilterRequest), typeof(ProductSearchRequest), typeof(ProductFacetsRequest) })
        {
            Assert.That(type.GetProperty("CategoryId"), Is.Null);
            Assert.That(type.GetProperty("BrandId"), Is.Null);
            Assert.That(type.GetProperty("CategoryIds").PropertyType, Is.EqualTo(typeof(int[])));
            Assert.That(type.GetProperty("BrandIds").PropertyType, Is.EqualTo(typeof(int[])));
        }
        var empty = new ProductSearchRequest { CategoryIds = Array.Empty<int>() };
        Assert.That(empty.SelectedCategoryIds, Is.Empty);
        Assert.That(empty.SelectedBrandIds, Is.Empty);
        var single = new ProductSearchRequest { CategoryIds = new[] { 2 }, BrandIds = new[] { 5 } };
        Assert.That(single.SelectedCategoryIds, Is.EqualTo(new[] { 2 }));
        Assert.That(single.SelectedBrandIds, Is.EqualTo(new[] { 5 }));
        Assert.That(Validator.TryValidateObject(single, new ValidationContext(single), new List<ValidationResult>(), true), Is.True);
    }

    [Test]
    public void SelectedCategoriesUnionVisibleDescendantsOnly()
    {
        var categories = new[] { new Category { Id = 1, TreePath = "/1/" },
            new Category { Id = 2, TreePath = "/1/2/" }, new Category { Id = 3, TreePath = "/3/" },
            new Category { Id = 4, TreePath = "/3/4/" }, new Category { Id = 5, TreePath = "/5/" },
            new Category { Id = 6, TreePath = "" }, new Category { Id = 10, TreePath = "/10/" } }.AsQueryable();
        var visible = categories.Where(x => x.Id != 4);
        Assert.That(ProductCatalogQueries.SelectedCategoryScope(visible, new[] { 1, 3 }, true), Is.EquivalentTo(new[] { 1, 2, 3 }));
        Assert.That(ProductCatalogQueries.SelectedCategoryScope(visible, new[] { 1, 3 }, false), Is.EquivalentTo(new[] { 1, 3 }));
        Assert.That(ProductCatalogQueries.SelectedCategoryScope(visible, new[] { 6 }, true), Is.EqualTo(new[] { 6 }));
    }

    [Test]
    public void TierOffersRequireQuantityAndCurrentStoreOrRole()
    {
        var tiers = new[] { new TierPrice { Id = 1, Quantity = 5 },
            new TierPrice { Id = 2, Quantity = 2, StoreId = 1, CustomerRoleId = 7 },
            new TierPrice { Id = 3, Quantity = 5, StoreId = 2 },
            new TierPrice { Id = 4, Quantity = 2, CustomerRoleId = 8 },
            new TierPrice { Id = 5, Quantity = 1, StoreId = 1 } }.AsQueryable();
        Assert.That(ProductCatalogQueries.EligibleTierPrices(tiers, 1, new[] { 7 }).Select(x => x.Id), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(ProductCatalogQueries.EligibleTierPrices(tiers, 1, Array.Empty<int>()).Select(x => x.Id), Is.EqualTo(new[] { 1 }));
        Assert.That(new ProductSearchRequest { HasTierPrice = false }.RequiresPriceSortAccess, Is.True);
        Assert.That(new ProductSearchRequest { Sort = CatalogSort.DiscountDesc }.RequiresPriceSortAccess, Is.True);
        Assert.That(new ProductSearchRequest { Sort = CatalogSort.ProfitMarginDesc }.RequiresPriceSortAccess, Is.True);
    }

    [TestCase(-1, 20, false)]
    [TestCase(20, 10, false)]
    [TestCase(10, 20, true)]
    public void FacetsValidatesPriceRange(int min, int max, bool expected)
    {
        var filter = new ProductFacetsRequest { MinPrice = min, MaxPrice = max };
        Assert.That(Validator.TryValidateObject(filter, new ValidationContext(filter),
            new List<ValidationResult>(), true), Is.EqualTo(expected));
    }

    [TestCase(null, true)]
    [TestCase("   ", true)]
    [TestCase("a", true)]
    [TestCase("rice", false)]
    public async Task ShortOrDisabledSearchReturnsEmptyWithoutQueryingDatabase(string term, bool enabled)
    {
        // All dependencies are deliberately null: a rejected/disabled search must not touch them.
        var facade = new CatalogFacade(null, null, null, null, null, null, null, null, null, null, new MediaSettings());
        var result = await facade.InstantSearchAsync(new InstantSearchRequest { Search = term },
            new SearchSettings { InstantSearchEnabled = enabled, InstantSearchTermMinLength = 2 },
            CancellationToken.None);
        Assert.That(result.Items, Is.Empty);
        Assert.That(result.Categories, Is.Empty);
        Assert.That(result.Brands, Is.Empty);
        Assert.That(result.HasMore, Is.False);
        Assert.That(result.Enabled, Is.EqualTo(enabled));
        Assert.That(result.Search, Is.EqualTo(term?.Trim() ?? string.Empty));
    }

    [Test]
    public void UsesOnlyNativeConfiguredSearchFields()
    {
        var settings = new SearchSettings { SearchFields = new List<string> { "sku", "category", "name", "sku" } };
        Assert.That(ProductCatalogQueries.SearchFields(settings), Is.EquivalentTo(new[] { "name", "sku" }));
    }

    [TestCase("rice", false, null, true)]
    [TestCase("rice", true, null, null)]
    [TestCase("", false, null, null)]
    [TestCase("rice", false, false, false)]
    [TestCase("rice", true, true, true)]
    public void AvailabilityDefaultsAndOverridesAreConsistent(string term, bool includeUnavailable,
        bool? requested, bool? expected)
    {
        Assert.That(ProductCatalogQueries.EffectiveStockFilter(new ProductSearchRequest { Search = term, InStock = requested },
            new SearchSettings { IncludeNotAvailable = includeUnavailable }), Is.EqualTo(expected));
    }

    [Test]
    public void FalseStockFilterSelectsOnlyUnavailableProducts()
    {
        var products = new[]
        {
            new Product { Id = 1, ManageInventoryMethodId = (int)ManageInventoryMethod.ManageStock,
                StockQuantity = 0, BackorderModeId = (int)BackorderMode.NoBackorders },
            new Product { Id = 2, ManageInventoryMethodId = (int)ManageInventoryMethod.ManageStock,
                StockQuantity = 2, BackorderModeId = (int)BackorderMode.NoBackorders },
            new Product { Id = 3, ManageInventoryMethodId = (int)ManageInventoryMethod.DontManageStock }
        }.AsQueryable();
        Assert.That(ProductCatalogQueries.ApplyStockFilter(products, false).Select(x => x.Id), Is.EqualTo(new[] { 1 }));
        Assert.That(ProductCatalogQueries.ApplyStockFilter(products, true).Select(x => x.Id), Is.EqualTo(new[] { 2, 3 }));
        Assert.That(ProductCatalogQueries.ApplyStockFilter(products, null).Count(), Is.EqualTo(3));
    }

    [Test]
    public void CatalogPriceFilterIsInclusiveAndUsesOnlyActiveSpecialPrice()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var products = new[]
        {
            new Product { Id = 1, Price = 100, SpecialPrice = 50, SpecialPriceStartDateTimeUtc = now },
            new Product { Id = 2, Price = 50, SpecialPrice = 20, SpecialPriceEndDateTimeUtc = now.AddDays(-1) },
            new Product { Id = 3, Price = 100, SpecialPrice = 50, SpecialPriceStartDateTimeUtc = now.AddDays(1) }
        }.AsQueryable();
        var filter = new ProductSearchRequest { MinPrice = 50, MaxPrice = 50, Sort = CatalogSort.PriceDesc };
        Assert.That(ProductCatalogQueries.ApplyCatalogPriceAndSort(products, filter, now).Select(x => x.Id),
            Is.EqualTo(new[] { 1, 2 }));
    }

    [TestCase(CatalogSort.NameAsc)]
    [TestCase(CatalogSort.NameDesc)]
    [TestCase(CatalogSort.PriceAsc)]
    [TestCase(CatalogSort.PriceDesc)]
    [TestCase(CatalogSort.Newest)]
    public void ExplicitSortUsesIdTieBreaker(CatalogSort sort)
    {
        var products = new[]
        {
            new Product { Id = 3, Name = "same", Price = 10 },
            new Product { Id = 1, Name = "same", Price = 10 },
            new Product { Id = 2, Name = "same", Price = 10 }
        }.AsQueryable();
        Assert.That(ProductCatalogQueries.ApplyCatalogPriceAndSort(products, new ProductSearchRequest { Sort = sort },
            DateTime.UtcNow).Select(x => x.Id), Is.EqualTo(new[] { 1, 2, 3 }));
    }

    [Test]
    public void InstantProductContractDoesNotExposePrice()
    {
        Assert.That(typeof(InstantSearchProductDto).GetProperties().Select(x => x.Name),
            Is.EquivalentTo(new[] { "Id", "Name", "Sku", "MediaFileId", "ImageUrl" }));
    }

    [TestCase("شير كم‌چرب", "شیر کم چرب", SearchMode.ExactMatch, true)]
    [TestCase("شير کم", "شیر کم‌چرب", SearchMode.StartsWith, true)]
    [TestCase("کم چرب", "شیر کم‌چرب", SearchMode.Contains, true)]
    [TestCase("کم چرب", "شیر کم‌چرب", SearchMode.ExactMatch, false)]
    [TestCase("شِير كم چرب ٩۰۰", "شیر کم‌چرب 900", SearchMode.ExactMatch, true)]
    [TestCase("مؤمن", "مومن", SearchMode.Contains, true)]
    public void PersianSimpleSearchNormalizesStoredAndInputText(string term, string name, SearchMode mode, bool expected)
    {
        var rows = new[] { new Product { Id = 1, Name = name } }.AsQueryable();
        var result = CatalogText.ApplyNormalizedSearch(rows, Array.Empty<LocalizedProperty>().AsQueryable(),
            term, new[] { "name" }, mode, 1);
        Assert.That(result.Any(), Is.EqualTo(expected));
    }

    [TestCase(SearchMode.ExactMatch, "شير ٩۰۰", "شير ٩۰۰", true)]
    [TestCase(SearchMode.ExactMatch, "شير ٩۰۰", "شیر 900", false)]
    [TestCase(SearchMode.StartsWith, "شير ٩۰۰", "شير ٩۰۰-A", true)]
    [TestCase(SearchMode.StartsWith, "شير ٩۰۰", "شیر 900-A", false)]
    [TestCase(SearchMode.Contains, "شير ٩۰۰", "A-شير ٩۰۰-B", true)]
    [TestCase(SearchMode.Contains, "شير ٩۰۰", null, false)]
    public void Persian_term_does_not_fold_technical_SKU(SearchMode mode, string term, string sku, bool expected)
    {
        var rows = new[] { new Product { Id = 1, Name = "milk", Sku = sku } }.AsQueryable();
        var result = CatalogText.ApplyNormalizedSearch(rows, Array.Empty<LocalizedProperty>().AsQueryable(),
            term, new[] { "sku" }, mode, 1);
        Assert.That(result.Any(), Is.EqualTo(expected));
    }

    [Test]
    public void PersianSearchUsesOnlyCurrentLanguageAndConfiguredFields()
    {
        var rows = new[] { new Product { Id = 1, Name = "milk" }, new Product { Id = 2, Name = "water" } }.AsQueryable();
        var translations = new[]
        {
            new LocalizedProperty { EntityId = 1, LanguageId = 2, LocaleKeyGroup = nameof(Product), LocaleKey = "Name", LocaleValue = "شير" },
            new LocalizedProperty { EntityId = 2, LanguageId = 3, LocaleKeyGroup = nameof(Product), LocaleKey = "Name", LocaleValue = "شیر" },
            new LocalizedProperty { EntityId = 2, LanguageId = 2, LocaleKeyGroup = nameof(Product), LocaleKey = "ShortDescription", LocaleValue = "شیر" }
        }.AsQueryable();
        Assert.That(CatalogText.ApplyNormalizedSearch(rows, translations, "شیر", new[] { "name" }, SearchMode.Contains, 2)
            .Select(x => x.Id), Is.EqualTo(new[] { 1 }));
        Assert.That(CatalogText.UseNormalizedSearch("شیر"), Is.True);
        Assert.That(CatalogText.UseNormalizedSearch("شیر + کم"), Is.False);
        Assert.That(CatalogText.UseNormalizedSearch("rice"), Is.False);
    }

    [Test]
    public void InactiveVariantStockDoesNotMakeAProductSellable()
    {
        var inactive = new Product { Id = 1, ManageInventoryMethodId = (int)ManageInventoryMethod.ManageStockByAttributes };
        inactive.ProductVariantAttributeCombinations.Add(new ProductVariantAttributeCombination { IsActive = false, StockQuantity = 10 });
        var active = new Product { Id = 2, ManageInventoryMethodId = (int)ManageInventoryMethod.ManageStockByAttributes };
        active.ProductVariantAttributeCombinations.Add(new ProductVariantAttributeCombination { IsActive = true, StockQuantity = 1 });
        var products = new[] { inactive, active }.AsQueryable();
        Assert.That(ProductCatalogQueries.ApplyStockFilter(products, true).Select(x => x.Id), Is.EqualTo(new[] { 2 }));
        Assert.That(ProductCatalogQueries.ApplyStockFilter(products, false).Select(x => x.Id), Is.EqualTo(new[] { 1 }));
    }

    [TestCase(CatalogSort.PriceAsc)]
    [TestCase(CatalogSort.PriceDesc)]
    public void PriceSortRetainsUnpricedProductsWithoutExposingTheirPrices(CatalogSort sort)
    {
        var products = new[]
        {
            new Product { Id = 1, Price = 10, CallForPrice = true },
            new Product { Id = 2, Price = 100 },
            new Product { Id = 3, Price = 50, CustomerEntersPrice = true }
        }.AsQueryable();
        Assert.That(ProductCatalogQueries.ApplyCatalogPriceAndSort(products, new ProductSearchRequest { Sort = sort }, DateTime.UtcNow)
            .Select(x => x.Id), Is.EqualTo(new[] { 2, 1, 3 }));
        Assert.That(ProductCatalogQueries.ApplyCatalogPriceAndSort(products, new ProductSearchRequest { MaxPrice = 200 }, DateTime.UtcNow)
            .Select(x => x.Id), Is.EqualTo(new[] { 2 }));
    }
}
