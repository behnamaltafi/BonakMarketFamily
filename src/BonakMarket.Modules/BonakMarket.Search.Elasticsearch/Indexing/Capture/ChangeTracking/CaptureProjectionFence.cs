using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Search.Elasticsearch.Domain;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// Called inside the same serializable transaction as the native projection.
// No ES write may originate from an intermediate, uncaptured source state.
internal static class CaptureProjectionFence
{
    internal static async Task<SearchCaptureCheckpoint> BeforeReadAsync(SmartDbContext db, IConfiguration configuration,
        string indexNamespace, long sourceVersion, CancellationToken ct)
    {
        string setting = configuration["BonakMarket:Search:Elasticsearch:ChangeTrackingEnabled"];
        if (string.IsNullOrEmpty(setting) || (bool.TryParse(setting, out bool enabled) && !enabled))
        {
            // Preserve offline maintenance without CT. Invalidate every prior
            // established epoch for this namespace before an unfenced projection.
            // Re-establishment always requires a new complete sweep.
            await InvalidateOtherEpochsAsync(db, indexNamespace, null, sourceVersion, ct);
            return null;
        }

        var checkpoint = await CaptureCoverageGate.ReadAsync(db, configuration, indexNamespace, ct);
        return checkpoint ?? throw new ProjectionDeferredException();
    }

    internal static async Task VerifyAfterReadAsync(SmartDbContext db, IConfiguration configuration,
        SearchCaptureCheckpoint before, string indexNamespace, CancellationToken ct)
    {
        if (before == null)
            return;

        var after = await CaptureCoverageGate.ReadAsync(db, configuration, indexNamespace, ct);
        if (after == null || before.CoverageEpoch != after.CoverageEpoch ||
            before.CapturedThroughVersion != after.CapturedThroughVersion ||
            before.SourceSignature != after.SourceSignature)
            throw new ProjectionDeferredException();
    }

    internal static Task<int> InvalidateOtherEpochsAsync(SmartDbContext db, string indexNamespace,
        Guid? exceptEpoch, long sourceVersion, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction == null || System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("Projection invalidation requires the caller transaction.");

        var query = db.Set<SearchCaptureCheckpoint>()
            .Where(x => x.IndexNamespace == indexNamespace && x.ProjectionFenceEstablished);
        if (exceptEpoch.HasValue)
        {
            Guid epoch = exceptEpoch.Value;
            query = query.Where(x => x.CoverageEpoch != epoch);
        }

        return query.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.ProjectionFenceEstablished, false)
                .SetProperty(x => x.ProductColumnMaskSafe, false)
                .SetProperty(x => x.RequiredSweepAfterVersion, x =>
                    x.RequiredSweepAfterVersion > sourceVersion ? x.RequiredSweepAfterVersion : sourceVersion), ct);
    }

    internal static void Establish(SearchCaptureCheckpoint checkpoint, long sourceVersion)
    {
        if (checkpoint.ProjectionFenceEstablished)
            return;

        if (!checkpoint.BootstrapComplete || !CaptureWindow.IsClosed(checkpoint) || checkpoint.FailureCode != null)
            throw new InvalidOperationException("The capture projection fence cannot be established.");

        checkpoint.RequiredSweepAfterVersion = Math.Max(checkpoint.RequiredSweepAfterVersion, sourceVersion);
        checkpoint.ProjectionFenceEstablished = true;
        checkpoint.UpdatedOnUtc = DateTime.UtcNow;
    }
}
