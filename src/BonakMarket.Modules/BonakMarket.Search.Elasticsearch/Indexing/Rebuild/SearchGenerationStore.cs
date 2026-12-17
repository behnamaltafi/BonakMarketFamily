using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Metadata belongs to the provider. Callers stage it in the same SQL transaction
// as the owned reservation or acknowledgement; this store never commits independently.
internal sealed class SearchGenerationStore(SmartDbContext db)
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

    internal async Task StageBatchAsync(BuildClaim claim, bool hasReconciliationPage,
        bool reconciliationExhausted, CancellationToken ct)
    {
        var build = claim.Build;
        if (build.State != SearchIndexBuildState.ScanComplete ||
            build.LanguageOffset != SearchBuildStore.ReadLanguageSnapshot(build).Length ||
            (reconciliationExhausted && !hasReconciliationPage))
            throw new InvalidOperationException("The generation acknowledgement is invalid.");

        var row = await ReadOrStageAsync(build, ct);
        if (build.SourceVersion <= row.LastAcknowledgedBatchVersion)
            throw new InvalidOperationException("The generation acknowledgement version did not advance.");

        // A legacy scan-complete coordinator is evidence of baseline completion,
        // but its old cursor is not evidence of a fully observed reconciliation pass.
        row.BaselineComplete = true;
        row.LastAcknowledgedBatchVersion = build.SourceVersion;
        row.UpdatedOnUtc = DateTime.UtcNow;

        if (!hasReconciliationPage)
            return;

        if (build.LastProductId == 0)
            row.SweepStartVersion = build.SourceVersion;

        if (!reconciliationExhausted)
            return;

        if (row.SweepStartVersion.HasValue)
        {
            row.LastCompletedSweepStartVersion = row.SweepStartVersion;
            row.LastCompletedSweepVersion = build.SourceVersion;
            row.LastSweepCompletedOnUtc = row.UpdatedOnUtc;
        }
        row.SweepStartVersion = null;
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
