using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Localization;
using BonakMarket.Data.Caching;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// SQL owns the non-expiring operation intent. No ES calls in this store.
// Once dispatched, an operation can only be confirmed, never blindly replayed.
internal sealed class SearchPublicationStore(SmartDbContext db, SearchBuildStore builds, IConfiguration configuration)
{
    internal static bool CanTarget(SearchIndexBuild build, Guid target)
    {
        if (build == null || target == Guid.Empty || build.State != SearchIndexBuildState.ScanComplete ||
            build.Paused || build.PublicationOperationId.HasValue || build.LeaseOwner.HasValue ||
            build.LeaseUntilUtc.HasValue || build.SourceVersion >= long.MaxValue ||
            build.SchemaVersion != ProductIndexSchema.Version || target == build.ActiveGenerationId)
            return false;

        if (build.PreviousGenerationId.HasValue &&
            (!build.ActiveGenerationId.HasValue || build.ActiveGenerationId == build.PreviousGenerationId))
            return false;

        // Publish the scanned candidate, or reverse two already-retained roles.
        // Do not rollback while a third, unpromoted candidate is awaiting publication.
        return target == build.GenerationId && target != build.PreviousGenerationId ||
            target == build.PreviousGenerationId &&
            (build.GenerationId == build.ActiveGenerationId || build.GenerationId == build.PreviousGenerationId);
    }

    // Read-only advisory inspection for the admin. Reuse the exact SQL evidence
    // predicate used by reservation; the actual mutation still rechecks it.
    internal async Task<bool> InspectEvidenceAsync(SearchIndexBuild expected, CancellationToken ct)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null)
            return false;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var current = await builds.ReadAsync(ct);
        if (current == null || current.GenerationId != expected.GenerationId ||
            current.SourceVersion != expected.SourceVersion ||
            current.ActiveGenerationId != expected.ActiveGenerationId ||
            current.PreviousGenerationId != expected.PreviousGenerationId ||
            (!CanTarget(current, current.GenerationId) &&
                !(current.PreviousGenerationId.HasValue && CanTarget(current, current.PreviousGenerationId.Value))))
            return false;

        bool valid = await HasPublicationEvidenceAsync(current, ct);
        await transaction.CommitAsync(ct);
        return valid;
    }

    internal async Task<SearchIndexBuild> ReserveAsync(Guid expectedGenerationId, long expectedSourceVersion,
        Guid target, CancellationToken ct)
    {
        builds.EnsureClean();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var build = await builds.ReadAsync(ct);
        if (!CanTarget(build, target) || build.GenerationId != expectedGenerationId ||
            build.SourceVersion != expectedSourceVersion)
            throw new InvalidOperationException("The publication request is stale or ineligible.");

        if (!await HasPublicationEvidenceAsync(build, ct))
            throw new InvalidOperationException("A current common reconciliation pass and processing policy are required.");

        var id = Guid.NewGuid();
        int changed = await Current(build).Where(x => x.PublicationOperationId == null &&
                x.LeaseOwner == null && x.LeaseUntilUtc == null && !x.Paused)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.PublicationOperationId, (Guid?)id)
                .SetProperty(x => x.PublicationTargetGenerationId, (Guid?)target)
                .SetProperty(x => x.PublicationStartedOnUtc, x => (DateTime?)DateTime.UtcNow)
                .SetProperty(x => x.PublicationDispatchedOnUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        if (changed != 1)
            throw new InvalidOperationException("The publication reservation was lost.");

        var reserved = await builds.ReadAsync(ct);
        await transaction.CommitAsync(ct);
        return reserved;
    }

    internal async Task<bool> MarkDispatchedAsync(SearchIndexBuild operation, CancellationToken ct)
    {
        builds.EnsureClean();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var current = await Pending(operation).AsNoTracking().AsNoCaching()
            .SingleOrDefaultAsync(ct);
        if (current == null || current.PublicationDispatchedOnUtc.HasValue ||
            !await HasPublicationEvidenceAsync(current, ct))
            return false;

        int changed = await Pending(operation).Where(x => x.PublicationDispatchedOnUtc == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.PublicationDispatchedOnUtc, x => (DateTime?)DateTime.UtcNow)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        if (changed != 1)
            return false;

        await transaction.CommitAsync(ct);
        return true;
    }

    internal async Task<bool> AbandonUndispatchedAsync(SearchIndexBuild operation, CancellationToken ct)
    {
        builds.EnsureClean();
        int changed = await Pending(operation).Where(x => x.PublicationDispatchedOnUtc == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.PublicationOperationId, (Guid?)null)
                .SetProperty(x => x.PublicationTargetGenerationId, (Guid?)null)
                .SetProperty(x => x.PublicationStartedOnUtc, (DateTime?)null)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        return changed == 1;
    }

    internal async Task<bool> ConfirmAsync(SearchIndexBuild operation, CancellationToken ct)
    {
        builds.EnsureClean();
        // Called only after the observed ES pair exactly matches the intended
        // outcome. The version boundary invalidates earlier sweep evidence.
        int changed = await Pending(operation).Where(x => x.PublicationDispatchedOnUtc != null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.ActiveGenerationId, operation.PublicationTargetGenerationId)
                .SetProperty(x => x.PreviousGenerationId, operation.ActiveGenerationId)
                .SetProperty(x => x.PublicationOperationId, (Guid?)null)
                .SetProperty(x => x.PublicationTargetGenerationId, (Guid?)null)
                .SetProperty(x => x.PublicationStartedOnUtc, (DateTime?)null)
                .SetProperty(x => x.PublicationDispatchedOnUtc, (DateTime?)null)
                .SetProperty(x => x.PublicationEpochVersion, x => x.SourceVersion + 1)
                .SetProperty(x => x.SourceVersion, x => x.SourceVersion + 1)
                .SetProperty(x => x.LastProductId, 0)
                .SetProperty(x => x.RetainedCursor, 0)
                .SetProperty(x => x.UpdatedOnUtc, x => DateTime.UtcNow), ct);
        return changed == 1;
    }

    private async Task<bool> HasPublicationEvidenceAsync(SearchIndexBuild build, CancellationToken ct)
    {
        int[] languages = SearchBuildStore.ReadLanguageSnapshot(build);
        if (build.LanguageOffset != languages.Length || build.FailureCode != null ||
            build.Attempt != 0 || build.RetainedAttempt != 0 ||
            !await SearchProcessingPolicy.IsEnabledAsync(db, requireLive: false, ct) ||
            await SearchBacklogGate.HasUnresolvedAsync(db, build.IndexNamespace, ct))
            return false;

        int? maxSweepAgeHours = await SearchProcessingPolicy.ReadSweepMaxAgeHoursAsync(db, ct);
        if (!maxSweepAgeHours.HasValue)
            return false;

        var published = await db.Set<Language>().AsNoTracking().AsNoCaching().Where(x => x.Published)
            .OrderBy(x => x.Id).Select(x => x.Id).Take(languages.Length + 1).ToArrayAsync(ct);
        if (!published.SequenceEqual(languages))
            return false;

        var ids = new BuildClaim(build, Guid.Empty).SynchronizationTargets().Select(x => x.Id).ToArray();
        var rows = await db.Set<SearchIndexGeneration>().AsNoTracking().AsNoCaching()
            .Where(x => x.IndexNamespace == build.IndexNamespace && ids.Contains(x.GenerationId))
            .ToArrayAsync(ct);
        if (rows.Length != ids.Length || rows.Any(x => !x.BaselineComplete ||
            x.SchemaVersion != ProductIndexSchema.Version || x.LanguageIdsJson != build.LanguageIdsJson ||
            x.LastAcknowledgedBatchVersion != build.SourceVersion ||
            x.UpdatedOnUtc < DateTime.UtcNow.AddMinutes(-2) || x.UpdatedOnUtc > DateTime.UtcNow ||
            !x.LastCompletedSweepStartVersion.HasValue || !x.LastCompletedSweepVersion.HasValue ||
            x.LastCompletedSweepStartVersion <= build.PublicationEpochVersion ||
            x.LastCompletedSweepVersion < x.LastCompletedSweepStartVersion ||
            x.LastCompletedSweepVersion > build.SourceVersion ||
            !x.LastCompletedSweepStartedOnUtc.HasValue || !x.LastSweepCompletedOnUtc.HasValue ||
            x.LastCompletedSweepStartedOnUtc < DateTime.UtcNow.AddHours(-maxSweepAgeHours.Value) ||
            x.LastSweepCompletedOnUtc < x.LastCompletedSweepStartedOnUtc ||
            x.LastSweepCompletedOnUtc > DateTime.UtcNow) ||
            rows.Select(x => x.LastCompletedSweepVersion).Distinct().Count() != 1 ||
            rows.Select(x => x.LastCompletedSweepStartVersion).Distinct().Count() != 1)
            return false;
        var capture = await CaptureCoverageGate.ReadAsync(db, configuration, build.IndexNamespace, ct);
        return capture != null && rows.All(x => CaptureCoverageGate.CoversSweep(capture, x.LastCompletedSweepStartVersion));
    }

    private IQueryable<SearchIndexBuild> Current(SearchIndexBuild build) =>
        db.Set<SearchIndexBuild>().Where(x => x.IndexNamespace == build.IndexNamespace &&
            x.GenerationId == build.GenerationId && x.SourceVersion == build.SourceVersion &&
            x.ActiveGenerationId == build.ActiveGenerationId && x.PreviousGenerationId == build.PreviousGenerationId);

    private IQueryable<SearchIndexBuild> Pending(SearchIndexBuild operation)
    {
        if (operation?.PublicationOperationId == null || operation.PublicationTargetGenerationId == null)
            throw new ArgumentException("A durable publication identity is required.");

        return Current(operation).Where(x => x.PublicationOperationId == operation.PublicationOperationId &&
            x.PublicationTargetGenerationId == operation.PublicationTargetGenerationId &&
            x.LeaseOwner == null && x.LeaseUntilUtc == null);
    }
}
