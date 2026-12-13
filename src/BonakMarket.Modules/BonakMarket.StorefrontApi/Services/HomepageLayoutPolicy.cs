using System.Globalization;
using System.Text.Json;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Bounds and validates app presentation configuration independently of storage and MVC.</summary>
internal static class HomepageLayoutPolicy
{
    internal const int SectionCount = 8;
    internal const int BannerCount = 3;
    internal const int MaxItems = 12;
    internal const int MaxTitleLength = 100;
    internal const int MaxOrder = 999;
    private const int MaxJsonLength = 32768;
    private const int MaxProductIdsLength = 200;

    internal static List<HomepageSectionModel> Empty()
        => Enumerable.Range(1, SectionCount).Select(i => new HomepageSectionModel
        {
            DisplayOrder = i * 10,
            Banners = Enumerable.Range(0, BannerCount).Select(_ => new HomepageBannerModel()).ToList()
        }).ToList();

    internal static List<HomepageSectionModel> Defaults()
    {
        var rows = Empty();
        rows[0].Kind = HomepageSectionKind.Categories;
        rows[1].Kind = HomepageSectionKind.FeaturedProducts;
        rows[2].Kind = HomepageSectionKind.BestSellers;
        rows[3].Kind = HomepageSectionKind.Brands;
        return rows;
    }

    internal static bool TryRead(string json, out List<HomepageSectionModel> sections)
    {
        sections = Empty();
        if (json == null)
        {
            sections = Defaults();
            return true;
        }

        if (json.Length > MaxJsonLength)
        {
            return false;
        }

        try
        {
            var rows = JsonSerializer.Deserialize<List<HomepageSectionModel>>(json);
            if (!IsValid(rows))
            {
                return false;
            }

            sections = rows;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static bool IsValid(IReadOnlyList<HomepageSectionModel> sections)
        => sections?.Count == SectionCount && sections.All(IsValidSection);

    private static bool IsValidSection(HomepageSectionModel row)
    {
        if (row == null || !Enum.IsDefined(row.Kind) ||
            row.DisplayOrder is < 0 or > MaxOrder ||
            row.ItemLimit is < 1 or > MaxItems ||
            (row.TitleEn?.Length ?? 0) > MaxTitleLength ||
            (row.TitleFa?.Length ?? 0) > MaxTitleLength ||
            (row.ProductIds?.Length ?? 0) > MaxProductIdsLength ||
            row.Banners?.Count != BannerCount || row.Banners.Any(x => x == null))
        {
            return false;
        }

        if (row.Kind == HomepageSectionKind.CuratedProducts)
        {
            return TryProductIds(row.ProductIds, out var ids) && ids.Length > 0;
        }

        if (row.Kind == HomepageSectionKind.Banners)
        {
            return row.Banners.Any(x => x.ImageId > 0) && row.Banners.All(IsValidBanner);
        }

        return true;
    }

    private static bool IsValidBanner(HomepageBannerModel banner)
        => (banner.ImageId ?? 0) >= 0 &&
            (banner.TargetProductId ?? 0) >= 0 && (banner.TargetCategoryId ?? 0) >= 0 &&
            !(banner.TargetProductId > 0 && banner.TargetCategoryId > 0) &&
            (banner.ImageId > 0 || !(banner.TargetProductId > 0 || banner.TargetCategoryId > 0));

    internal static bool TryProductIds(string input, out int[] ids)
    {
        ids = Array.Empty<int>();
        if (string.IsNullOrWhiteSpace(input))
        {
            return true;
        }

        if (input.Length > MaxProductIdsLength)
        {
            return false;
        }

        var tokens = input.Split(',', StringSplitOptions.TrimEntries);
        if (tokens.Length > MaxItems)
        {
            return false;
        }

        var ordered = new List<int>(tokens.Length);
        foreach (var token in tokens)
        {
            if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ||
                id <= 0 || ordered.Contains(id))
            {
                return false;
            }

            ordered.Add(id);
        }

        ids = ordered.ToArray();
        return true;
    }

    internal static string Serialize(IReadOnlyList<HomepageSectionModel> sections)
    {
        if (!IsValid(sections))
        {
            throw new ArgumentException("Invalid homepage layout.", nameof(sections));
        }

        // Do not persist stale fields from a section whose type has been changed.
        var normalized = sections.Select(row => new HomepageSectionModel
        {
            Kind = row.Kind,
            DisplayOrder = row.DisplayOrder,
            ItemLimit = row.ItemLimit,
            TitleEn = row.Kind == HomepageSectionKind.Disabled ? null : row.TitleEn?.Trim(),
            TitleFa = row.Kind == HomepageSectionKind.Disabled ? null : row.TitleFa?.Trim(),
            ProductIds = row.Kind == HomepageSectionKind.CuratedProducts && TryProductIds(row.ProductIds, out var ids)
                ? string.Join(",", ids) : null,
            Banners = row.Banners.Select(banner => row.Kind == HomepageSectionKind.Banners && banner.ImageId > 0
                ? new HomepageBannerModel
                {
                    ImageId = banner.ImageId,
                    TargetProductId = banner.TargetProductId > 0 ? banner.TargetProductId : null,
                    TargetCategoryId = banner.TargetCategoryId > 0 ? banner.TargetCategoryId : null
                }
                : new HomepageBannerModel()).ToList()
        });
        return JsonSerializer.Serialize(normalized);
    }

    internal static string Code(HomepageSectionKind kind) => kind switch
    {
        HomepageSectionKind.Banners => "banners",
        HomepageSectionKind.Categories => "categories",
        HomepageSectionKind.Brands => "brands",
        HomepageSectionKind.FeaturedProducts => "featured_products",
        HomepageSectionKind.BestSellers => "bestsellers",
        HomepageSectionKind.Newest => "newest",
        HomepageSectionKind.CuratedProducts => "curated_products",
        _ => "disabled"
    };

    internal static string Title(HomepageSectionModel row, bool persian, string fallback)
    {
        var preferred = persian ? row.TitleFa : row.TitleEn;
        return string.IsNullOrWhiteSpace(preferred) ? fallback : preferred.Trim();
    }
}
