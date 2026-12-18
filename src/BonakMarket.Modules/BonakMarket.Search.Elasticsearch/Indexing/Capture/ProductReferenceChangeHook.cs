using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Data;
using BonakMarket.Data.Hooks;
using EfState = Microsoft.EntityFrameworkCore.EntityState;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture;

// Tracked relationship updates can move an association between products. Capture
// both persisted and new identities, with separate predicates for the two snapshots.
internal abstract class ProductReferenceChangeHook<TEntity>(SearchChangePublisher publisher) : AsyncDbSaveHook<TEntity>
    where TEntity : class
{
    protected abstract string ProductIdProperty { get; }
    protected abstract bool HasIndexedChange(IHookedEntity entry);
    protected virtual bool Includes(IHookedEntity entry, bool original) => true;

    public override Task<HookResult> OnBeforeSaveAsync(IHookedEntity entry, CancellationToken cancelToken) =>
        Task.FromResult(HookResult.Ok);

    public override async Task OnBeforeSaveCompletedAsync(IEnumerable<IHookedEntity> entries, CancellationToken cancelToken)
    {
        foreach (var group in entries.GroupBy(x => x.DbContext))
        {
            cancelToken.ThrowIfCancellationRequested();
            if (group.Key is not SmartDbContext db)
                continue;

            var ids = group.SelectMany(ReadIds).Distinct().ToArray();
            if (ids.Length > 0)
                await publisher.StageAsync(db, ids, cancelToken);
        }
    }

    private IEnumerable<int> ReadIds(IHookedEntity entry)
    {
        var state = entry.Entry.State;
        if (state == EfState.Modified && !HasIndexedChange(entry))
            yield break;

        var property = entry.Entry.Property(ProductIdProperty);
        if ((state is EfState.Modified or EfState.Deleted) && Includes(entry, true) &&
            property.OriginalValue is int oldId && oldId > 0)
            yield return oldId;

        if ((state is EfState.Added or EfState.Modified) && Includes(entry, false) &&
            !property.IsTemporary && property.CurrentValue is int newId && newId > 0)
            yield return newId;
    }

    protected static T Read<T>(IHookedEntity entry, string propertyName, bool original)
    {
        var property = entry.Entry.Property(propertyName);
        return (original ? property.OriginalValue : property.CurrentValue) is T value ? value : default;
    }

    protected static bool AnyModified(IHookedEntity entry, params string[] propertyNames) =>
        propertyNames.Any(name => entry.Entry.Property(name).IsModified);
}
