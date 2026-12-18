using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Metadata belongs to the provider. Callers stage it in the same SQL transaction
// as the owned reservation or acknowledgement; this store never commits independently.
internal sealed class SearchGenerationStore(SmartDbContext db, IConfiguration configuration)
{
    internal void StageReservation(SearchIndexBuild build)
    {
        RequireTransaction();
        db.Set<SearchIndexGeneration>().Add(CreateMetadata(build));
    }

    internal async Task StageBaselineCompleteAsync(BuildClaim claim, CancellationToken ct)
    {
        var row = await ReadOrStageAsync(claim.Build, ct);
        row.BaselineComplete = true;
        row.UpdatedOnUtc = DateTime.UtcNow;
    }

    // Verify retained metadata before any external writes. Legacy inactive
    // builds can be adopted at acknowledgement; published roles cannot.
    internal async Task ValidateTargetsAsync(BuildClaim claim, CancellationToken ct)
    {
        var ids = claim.SynchronizationTargets().Select(x => x.Id).ToArray();
        var rows = await db.Set<SearchIndexGeneration>().AsNoTracking().AsNoCaching()
            .Where(x => x.IndexNamespace == claim.Build.IndexNamespace && ids.Contains(x.GenerationId))
            .ToArrayAsync(ct);
        var byId = rows.ToDictionary(x => x.GenerationId);

        foreach (var id in ids)
        {
            if (byId.TryGetValue(id, out var row))
                ValidateTarget(claim.Build, row);
            else if (IsRetained(claim.Build, id) || id != claim.Build.GenerationId)
                throw new InvalidOperationException("A retained generation is missing its metadata.");
        }
    }

    // Called under the worker's existing durable lease (or read-only by the admin).
    // A partial checkpoint always resumes; only the start of a new sweep is delayed.
    internal async Task<DateTime> ReadNextSweepDueUtcAsync(BuildClaim claim, int intervalHours,
        DateTime nowUtc, CancellationToken ct)
    {
        if (claim.ReconciliationCursor > 0)
            return nowUtc;

        var ids = claim.SynchronizationTargets().Select(x => x.Id).ToArray();
        var rows = await db.Set<SearchIndexGeneration>().AsNoTracking().AsNoCaching()
            .Where(x => x.IndexNamespace == claim.Build.IndexNamespace && ids.Contains(x.GenerationId))
            .ToArrayAsync(ct);

        long requiredVersion = claim.Build.PublicationEpochVersion;
        if (CaptureConfiguration.TryGetEpoch(configuration, out var epoch))
        {
            long? captureRequiredVersion = await db.Set<SearchCaptureCheckpoint>().AsNoTracking().AsNoCaching()
                .Where(x => x.IndexNamespace == claim.Build.IndexNamespace && x.CoverageEpoch == epoch)
                .Select(x => (long?)x.RequiredSweepAfterVersion).SingleOrDefaultAsync(ct);
            requiredVersion = Math.Max(requiredVersion, captureRequiredVersion.GetValueOrDefault());
        }

        return SearchReconciliationSchedule.NextDueUtc(nowUtc, intervalHours, requiredVersion, ids.Length, rows);
    }

    internal async Task StageBatchAsync(BuildClaim claim, bool hasReconciliationPage,
        bool reconciliationExhausted, CancellationToken ct)
    {
        var build = claim.Build;
        if ((!claim.RetainedOnly && (build.State != SearchIndexBuildState.ScanComplete ||
                build.LanguageOffset != SearchBuildStore.ReadLanguageSnapshot(build).Length)) ||
            (claim.RetainedOnly && (!build.ActiveGenerationId.HasValue ||
                (build.State == SearchIndexBuildState.ScanComplete && !build.Paused))) ||
            (reconciliationExhausted && !hasReconciliationPage))
            throw new InvalidOperationException("The generation acknowledgement is invalid.");

        RequireTransaction();
        var ids = claim.SynchronizationTargets().Select(x => x.Id).ToArray();
        var rows = await db.Set<SearchIndexGeneration>().AsNoCaching()
            .Where(x => x.IndexNamespace == build.IndexNamespace && ids.Contains(x.GenerationId))
            .ToArrayAsync(ct);
        var byId = rows.ToDictionary(x => x.GenerationId);

        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var row))
            {
                if (IsRetained(build, id) || id != build.GenerationId)
                    throw new InvalidOperationException("A retained generation is missing its metadata.");
                row = CreateMetadata(build);
                db.Set<SearchIndexGeneration>().Add(row);
            }

            ValidateTarget(build, row);
            RecordBatch(claim, row, hasReconciliationPage, reconciliationExhausted);
        }
    }

    private static void RecordBatch(BuildClaim claim, SearchIndexGeneration row,
        bool hasReconciliationPage, bool reconciliationExhausted)
    {
        var build = claim.Build;
        if (build.SourceVersion <= row.LastAcknowledgedBatchVersion)
            throw new InvalidOperationException("The generation acknowledgement version did not advance.");

        // A legacy scan-complete coordinator is evidence of baseline completion,
        // but its old cursor is not evidence of a fully observed reconciliation pass.
        row.BaselineComplete = true;
        row.LastAcknowledgedBatchVersion = build.SourceVersion;
        row.UpdatedOnUtc = DateTime.UtcNow;

        if (!hasReconciliationPage)
            return;

        if (claim.ReconciliationCursor == 0)
        {
            row.SweepStartVersion = build.SourceVersion;
            // Claim time was assigned by SQL before reading or writing the page.
            row.SweepStartedOnUtc = build.UpdatedOnUtc;
        }

        if (!reconciliationExhausted)
            return;

        if (row.SweepStartVersion.HasValue && row.SweepStartedOnUtc.HasValue)
        {
            row.LastCompletedSweepStartedOnUtc = row.SweepStartedOnUtc;
            row.LastCompletedSweepStartVersion = row.SweepStartVersion;
            row.LastCompletedSweepVersion = build.SourceVersion;
            row.LastSweepCompletedOnUtc = row.UpdatedOnUtc;
        }
        row.SweepStartVersion = null;
        row.SweepStartedOnUtc = null;
    }

    private static bool IsRetained(SearchIndexBuild build, Guid id) =>
        id == build.ActiveGenerationId || id == build.PreviousGenerationId;

    private static void ValidateTarget(SearchIndexBuild build, SearchIndexGeneration row)
    {
        // Until a schema/language migration protocol exists, all write targets
        // must share the current mapping and exactly the same language snapshot.
        if (row.SchemaVersion != ProductIndexSchema.Version ||
            !string.Equals(row.LanguageIdsJson, build.LanguageIdsJson, StringComparison.Ordinal) ||
            (IsRetained(build, row.GenerationId) && !row.BaselineComplete) ||
            row.LastAcknowledgedBatchVersion >= build.SourceVersion)
            throw new InvalidOperationException("The index synchronization target is incompatible.");
    }

    private async Task<SearchIndexGeneration> ReadOrStageAsync(SearchIndexBuild build, CancellationToken ct)
    {
        RequireTransaction();
        var expected = CreateMetadata(build);
        var row = await db.Set<SearchIndexGeneration>().AsNoCaching().SingleOrDefaultAsync(x =>
            x.IndexNamespace == build.IndexNamespace && x.GenerationId == build.GenerationId, ct);
        if (row == null)
        {
            // Additive upgrade: adopt only the existing coordinator identity,
            // never infer an active alias or fabricate a historical checkpoint.
            db.Set<SearchIndexGeneration>().Add(expected);
            return expected;
        }

        if (row.SchemaVersion != expected.SchemaVersion ||
            !string.Equals(row.LanguageIdsJson, expected.LanguageIdsJson, StringComparison.Ordinal))
            throw new InvalidOperationException("The generation metadata does not match the coordinator.");
        return row;
    }

    private static SearchIndexGeneration CreateMetadata(SearchIndexBuild build)
    {
        ProductIndexGeneration.FromId(build.IndexNamespace, build.GenerationId);
        SearchBuildStore.ReadLanguageSnapshot(build);
        if (build.SchemaVersion != ProductIndexSchema.Version)
            throw new InvalidOperationException("The generation schema is incompatible.");

        return new SearchIndexGeneration
        {
            IndexNamespace = build.IndexNamespace,
            GenerationId = build.GenerationId,
            SchemaVersion = build.SchemaVersion,
            LanguageIdsJson = build.LanguageIdsJson,
            CreatedOnUtc = build.CreatedOnUtc,
            UpdatedOnUtc = DateTime.UtcNow
        };
    }

    private void RequireTransaction()
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction == null || System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("Generation metadata requires the coordinator SQL transaction.");
    }
}
