using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Data.Caching;
using BonakMarket.Messaging.Domain;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Capture;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

namespace BonakMarket.Search.Elasticsearch.Search.Storefront;

// Conservative, point-in-time readiness check. It is not a catalog snapshot
// or evidence that every source mutation was captured.
internal sealed class ActiveGenerationReadiness(IDbContextFactory<SmartDbContext> contexts,
    Microsoft.Extensions.Configuration.IConfiguration configuration)
{
    // Provisional deployment bounds, not measured freshness guarantees.
    private static readonly TimeSpan MaxBatchAge = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MaxCompletedSweepAge = TimeSpan.FromHours(3);

    internal async Task<ProductIndexGeneration> ReadAsync(int? languageId, CancellationToken ct)
    {
        var indexNamespace = configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"];
        ProductIndexGeneration.ValidateNamespace(indexNamespace);
        if (System.Transactions.Transaction.Current != null)
            return null;

        await using var db = await contexts.CreateDbContextAsync(ct);
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
            return null;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var build = await db.Set<SearchIndexBuild>().AsNoTracking().AsNoCaching()
            .SingleOrDefaultAsync(x => x.IndexNamespace == indexNamespace, ct);
        if (build == null || !build.ActiveGenerationId.HasValue ||
            build.PublicationOperationId.HasValue || build.SchemaVersion != ProductIndexSchema.Version ||
            build.PublicationEpochVersion <= 0 ||
            (build.State == SearchIndexBuildState.ScanComplete && (build.Paused || build.Attempt != 0)) ||
            (build.State != SearchIndexBuildState.ScanComplete && build.RetainedAttempt != 0))
            return null;

        var active = await db.Set<SearchIndexGeneration>().AsNoTracking().AsNoCaching()
            .SingleOrDefaultAsync(x => x.IndexNamespace == indexNamespace &&
                x.GenerationId == build.ActiveGenerationId &&
                x.BaselineComplete && x.SchemaVersion == ProductIndexSchema.Version &&
                x.LastAcknowledgedBatchVersion > build.PublicationEpochVersion &&
                x.LastAcknowledgedBatchVersion <= build.SourceVersion &&
                x.UpdatedOnUtc >= DateTime.UtcNow.Subtract(MaxBatchAge) &&
                x.UpdatedOnUtc <= DateTime.UtcNow &&
                x.LastSweepCompletedOnUtc >= DateTime.UtcNow.Subtract(MaxCompletedSweepAge) &&
                x.LastSweepCompletedOnUtc <= DateTime.UtcNow &&
                x.LastCompletedSweepStartVersion > build.PublicationEpochVersion &&
                x.LastCompletedSweepVersion >= x.LastCompletedSweepStartVersion &&
                x.LastCompletedSweepVersion <= x.LastAcknowledgedBatchVersion, ct);

        if (active == null || active.LanguageIdsJson != build.LanguageIdsJson)
            return null;

        var languages = SearchBuildStore.ReadLanguageSnapshot(build);
        if (languageId.HasValue && !languages.Contains(languageId.Value))
            return null;
        var published = await db.Set<Language>().AsNoTracking().AsNoCaching().Where(x => x.Published)
            .OrderBy(x => x.Id).Select(x => x.Id).Take(languages.Length + 1).ToArrayAsync(ct);
        if (!published.SequenceEqual(languages))
            return null;

        // Local delivery changes outbox/inbox atomically and handler completion
        // stages SearchIndexWork in the same transaction. Check all stages, not
        // only the final queue. No payload or exception text is materialized.
        if (await db.Set<OutboxMessage>().AsNoTracking().AsNoCaching().AnyAsync(x =>
                x.MessageType == SearchProductsChangedMessage.MessageType && x.Status != OutboxStatus.Published, ct) ||
            await db.Set<InboxMessage>().AsNoTracking().AsNoCaching().AnyAsync(x =>
                x.ConsumerName == SearchProductsChangedHandler.ConsumerName && x.Status != InboxStatus.Processed, ct) ||
            await db.Set<SearchIndexWork>().AsNoTracking().AsNoCaching().AnyAsync(x =>
                x.IndexNamespace == indexNamespace && x.Revision > x.ProcessedRevision, ct))
            return null;

        await transaction.CommitAsync(ct);
        return ProductIndexGeneration.FromId(indexNamespace, active.GenerationId);
    }
}
