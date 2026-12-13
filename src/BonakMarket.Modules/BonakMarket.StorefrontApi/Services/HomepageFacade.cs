using Microsoft.EntityFrameworkCore;
using BonakMarket.Core;
using BonakMarket.Core.Catalog;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Content.Media;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.StorefrontApi.Configuration;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Composes the app layout using existing scoped catalog, media and pricing services.</summary>
public sealed class HomepageFacade(ISettingFactory settings, SmartDbContext db, StorefrontRequestContext request,
    IWorkContext work, ILocalizationService localization, CatalogSettings catalogSettings,
    CatalogFacade catalog, CatalogQueries queries, ProductCatalogMapper mapper, IMediaService media)
{
    public async Task<HomepageDto> GetAsync(CancellationToken ct)
    {
        var config = await settings.LoadSettingsAsync<HomepageLayoutSettings>(request.StoreId);
        if (!HomepageLayoutPolicy.TryRead(config.LayoutJson, out var rows))
        {
            return new(Array.Empty<HomepageSectionDto>());
        }

        var sections = new List<HomepageSectionDto>();
        var banners = await HomepageBannerMedia.LoadAsync(media, rows
            .Where(x => x.Kind == HomepageSectionKind.Banners)
            .SelectMany(x => x.Banners).Where(x => x.ImageId > 0).Select(x => x.ImageId.Value), ct);
        foreach (var (row, index) in rows.Select((row, index) => (row, index))
            .Where(x => x.row.Kind != HomepageSectionKind.Disabled)
            .OrderBy(x => x.row.DisplayOrder).ThenBy(x => x.index))
        {
            ct.ThrowIfCancellationRequested();
            var type = HomepageLayoutPolicy.Code(row.Kind);
            var isPersian = work.WorkingLanguage.LanguageCulture?.StartsWith("fa", StringComparison.OrdinalIgnoreCase) == true;
            var title = HomepageLayoutPolicy.Title(row, isPersian, localization.GetResource("Plugins.StorefrontApi.Home.Kind." + row.Kind));
            var section = new HomepageSectionDto(index + 1, type, title);
            section = await PopulateAsync(section, row, banners, ct);
            if (section.Products.Count + section.Categories.Count + section.Brands.Count + section.Banners.Count > 0)
            {
                sections.Add(section);
            }
        }

        return new(sections);
    }

    private async Task<HomepageSectionDto> PopulateAsync(HomepageSectionDto section, HomepageSectionModel row,
        IReadOnlyDictionary<int, MediaFileInfo> banners, CancellationToken ct)
    {
        switch (row.Kind)
        {
            case HomepageSectionKind.Banners:
                return section with { Banners = await BannersAsync(row, banners, ct) };
            case HomepageSectionKind.Categories:
                return section with { Categories = (await queries.CategoriesAsync(new CategorySearchRequest
                    { ShowOnHomePage = true, PageSize = row.ItemLimit }, ct)).Items };
            case HomepageSectionKind.Brands:
                if (catalogSettings.ShowManufacturersOnHomepage && catalogSettings.ManufacturerItemsToDisplayOnHomepage > 0)
                {
                    var limit = Math.Min(row.ItemLimit, catalogSettings.ManufacturerItemsToDisplayOnHomepage);
                    return section with { Brands = (await queries.BrandsAsync(new BrandSearchRequest { PageSize = limit }, ct)).Items };
                }
                return section;
            case HomepageSectionKind.FeaturedProducts:
                return section with { Products = (await catalog.SearchAsync(new ProductSearchRequest
                    { ShowOnHomePage = true, PageSize = row.ItemLimit }, ct)).Items };
            case HomepageSectionKind.BestSellers:
                if (catalogSettings.ShowBestsellersOnHomepage && catalogSettings.NumberOfBestsellersOnHomepage > 0)
                {
                    var limit = Math.Min(row.ItemLimit, catalogSettings.NumberOfBestsellersOnHomepage);
                    return section with { Products = (await catalog.SearchAsync(new ProductSearchRequest
                        { Sort = CatalogSort.BestSellers, PageSize = limit }, ct)).Items };
                }
                return section;
            case HomepageSectionKind.Newest:
                return section with { Products = (await catalog.SearchAsync(new ProductSearchRequest
                    { Sort = CatalogSort.Newest, PageSize = row.ItemLimit }, ct)).Items };
            case HomepageSectionKind.CuratedProducts:
                return section with { Products = await CuratedAsync(row, ct) };
            default:
                return section;
        }
    }

    private async Task<List<ProductDto>> CuratedAsync(HomepageSectionModel row, CancellationToken ct)
    {
        if (!HomepageLayoutPolicy.TryProductIds(row.ProductIds, out var ids))
        {
            return new();
        }

        var products = await StorefrontScope.Products(db, request.Customer, request.StoreId).AsNoTracking()
            .Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var ordered = ids.Where(products.ContainsKey).Take(row.ItemLimit).Select(id => products[id]).ToList();
        return await mapper.MapAsync(ordered, true, ct: ct);
    }

    private async Task<List<HomepageBannerDto>> BannersAsync(HomepageSectionModel row,
        IReadOnlyDictionary<int, MediaFileInfo> files, CancellationToken ct)
    {
        var selected = row.Banners.Where(x => x.ImageId > 0 && files.ContainsKey(x.ImageId.Value)).ToList();
        var productIds = selected.Where(x => x.TargetProductId > 0).Select(x => x.TargetProductId.Value).Distinct().ToArray();
        var categoryIds = selected.Where(x => x.TargetCategoryId > 0).Select(x => x.TargetCategoryId.Value).Distinct().ToArray();
        var visibleProducts = productIds.Length == 0 ? new List<int>() :
            await StorefrontScope.Products(db, request.Customer, request.StoreId, forDetail: true).AsNoTracking()
                .Where(x => productIds.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
        var visibleCategories = categoryIds.Length == 0 ? new List<int>() :
            await StorefrontScope.Categories(db, request.Customer, request.StoreId).AsNoTracking()
                .Where(x => categoryIds.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);

        var result = new List<HomepageBannerDto>();
        foreach (var banner in selected)
        {
            if ((banner.TargetProductId > 0 && !visibleProducts.Contains(banner.TargetProductId.Value)) ||
                (banner.TargetCategoryId > 0 && !visibleCategories.Contains(banner.TargetCategoryId.Value)))
            {
                continue;
            }

            var url = media.GetUrl(files[banner.ImageId.Value], 0, doFallback: false);
            if (!string.IsNullOrEmpty(url))
            {
                result.Add(new(banner.ImageId.Value, url, banner.TargetProductId > 0 ? banner.TargetProductId : null,
                    banner.TargetCategoryId > 0 ? banner.TargetCategoryId : null));
            }
        }

        return result;
    }
}
