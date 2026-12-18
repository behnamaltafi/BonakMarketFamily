using System.Data.Common;
using System.Net.Http;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Catalog.Search;
using BonakMarket.Core.Search;
using BonakMarket.Data.Caching;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.StorefrontApi.Search;

// Only the delivery adapter composes the optional match set into the already
// scoped SQL query. A provider cannot bypass native filters or choose page size.
internal static class StorefrontCandidateQuery
{
    internal const int MaxCandidates = 1000;
    private const int MaxRankGroups = 16;
    private const int MaxRank = 100;

    internal static async Task<StorefrontSearchCandidate[]> TryReadAsync(
        IEnumerable<IStorefrontProductCandidateSource> sources, string term, int storeId, int languageId,
        SearchMode mode, string[] fields, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (sources == null || mode != SearchMode.Contains || storeId <= 0 || languageId <= 0 ||
            string.IsNullOrWhiteSpace(term) || term.Length > StorefrontLimits.MaxSearchLength ||
            !fields.Contains(CatalogSearchQuery.KnownFilters.Name))
            return null;

        var available = sources.Take(2).ToArray();
        if (available.Length != 1 || available[0] == null)
            return null;

        try
        {
            var hits = await available[0].TryReadAsync(term, storeId, languageId, mode,
                fields.Contains(CatalogSearchQuery.KnownFilters.Sku),
                fields.Contains(CatalogSearchQuery.KnownFilters.ShortDescription), ct);
            ct.ThrowIfCancellationRequested();
            return Validate(hits);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or DbException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    internal static StorefrontSearchCandidate[] Validate(IReadOnlyList<StorefrontSearchCandidate> hits)
    {
        // Keep the native zero-hit path as a conservative fallback: native
        // Contains can find literal infixes not covered by smart matching.
        if (hits == null || hits.Count == 0 || hits.Count > MaxCandidates)
            return null;

        var snapshot = hits.ToArray();
        if (snapshot.Length != hits.Count ||
            snapshot.Any(x => x == null || x.ProductId <= 0 || x.Rank <= 0 || x.Rank > MaxRank) ||
            snapshot.Select(x => x.ProductId).Distinct().Count() != snapshot.Length ||
            snapshot.Select(x => x.Rank).Distinct().Count() > MaxRankGroups)
            return null;

        return snapshot;
    }

    internal static IQueryable<Product> Restrict(IQueryable<Product> source, StorefrontSearchCandidate[] hits)
    {
        var ids = hits.Select(x => x.ProductId).ToArray();
        // EF Core 10 otherwise expands each ID into individual scalar parameters.
        // The per-query JSON collection parameter avoids exhausting SQL Server's
        // parameter budget when filters and ranking also contain collections.
        return source.AsNoCaching().Where(x => EF.Parameter(ids).Contains(x.Id));
    }

    internal static bool UseRelevance(ProductFilterRequest filter, SearchSettings settings) =>
        (filter is not ProductSearchRequest sorted || sorted.Sort == CatalogSort.Initial) &&
        filter.ShowOnHomePage != true && !settings.UseFeaturedSorting &&
        filter.SelectedCategoryIds.Length == 0 && filter.SelectedBrandIds.Length == 0;

    internal static IQueryable<Product> Rank(IQueryable<Product> source, StorefrontSearchCandidate[] hits)
    {
        IOrderedQueryable<Product> ordered = null;
        // Disjoint rank groups, highest first. Every candidate participates in
        // SQL-side sorting before paging. Do not create one CASE branch per ID.
        foreach (var group in hits.GroupBy(x => x.Rank).OrderByDescending(x => x.Key))
        {
            var ids = group.Select(x => x.ProductId).ToArray();
            ordered = ordered == null
                ? source.OrderByDescending(x => EF.Parameter(ids).Contains(x.Id))
                : ordered.ThenByDescending(x => EF.Parameter(ids).Contains(x.Id));
        }
        return ordered == null ? source : ordered.ThenBy(x => x.Id);
    }
}
