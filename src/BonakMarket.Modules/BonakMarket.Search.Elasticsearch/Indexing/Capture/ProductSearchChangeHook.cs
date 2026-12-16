using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Data.Hooks;
using EfState = Microsoft.EntityFrameworkCore.EntityState;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture;

// Important also covers native importer scopes. Identity-generated new products,
// suppressed hooks and direct SQL still require independent reconciliation.
[Important]
internal sealed class ProductSearchChangeHook(SearchChangePublisher publisher) : AsyncDbSaveHook<Product>
{
    private static readonly string[] IndexedProperties =
    [
        nameof(Product.Name), nameof(Product.ShortDescription), nameof(Product.MetaKeywords),
        nameof(Product.Sku), nameof(Product.Gtin), nameof(Product.ManufacturerPartNumber),
        nameof(Product.Published), nameof(Product.Deleted), nameof(Product.IsSystemProduct),
        nameof(Product.Visibility), nameof(Product.LimitedToStores), nameof(Product.SubjectToAcl)
    ];

    // Do not return Void based on settings or entity values: the native registry
    // permanently removes void hooks for the corresponding state and stage.
    public override Task<HookResult> OnBeforeSaveAsync(IHookedEntity entry, CancellationToken cancelToken) =>
        Task.FromResult(HookResult.Ok);

    public override async Task OnBeforeSaveCompletedAsync(IEnumerable<IHookedEntity> entries, CancellationToken cancelToken)
    {
        foreach (var group in entries.Where(IsAffected).GroupBy(x => x.DbContext))
        {
            cancelToken.ThrowIfCancellationRequested();
            if (group.Key is SmartDbContext db)
                await publisher.StageAsync(db, group.Select(x => x.Entity.Id), cancelToken);
        }
    }

    private static bool IsAffected(IHookedEntity entry)
    {
        if (entry.Entity is not Product product || product.Id <= 0 ||
            entry.Entry.Property(nameof(Product.Id)).IsTemporary)
            return false;

        return entry.Entry.State is EfState.Added or EfState.Deleted ||
            (entry.Entry.State == EfState.Modified && IndexedProperties.Any(name => entry.Entry.Property(name).IsModified));
    }
}
