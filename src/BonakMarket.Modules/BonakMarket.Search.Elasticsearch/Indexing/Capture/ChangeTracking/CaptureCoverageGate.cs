using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;
using BonakMarket.Search.Elasticsearch.Domain;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// Caller owns a short SQL snapshot. No capture writes or external requests.
internal static class CaptureCoverageGate
{
    internal static async Task<SearchCaptureCheckpoint> ReadAsync(SmartDbContext db, IConfiguration configuration,
        string indexNamespace, CancellationToken ct)
    {
        if (!CaptureConfiguration.TryGetEpoch(configuration, out var epoch))
            return null;

        var checkpoint = await db.Set<SearchCaptureCheckpoint>().AsNoTracking().AsNoCaching()
            .SingleOrDefaultAsync(x => x.IndexNamespace == indexNamespace && x.CoverageEpoch == epoch, ct);
        if (checkpoint == null || !checkpoint.ProjectionFenceEstablished || !checkpoint.BootstrapComplete || checkpoint.BootstrapKind != 0 ||
            checkpoint.BootstrapCursor != 0 || checkpoint.FailureCode != null || checkpoint.RequiredSweepAfterVersion < 0 ||
            !CaptureWindow.IsClosed(checkpoint))
            return null;

        var snapshot = await new CaptureSourceReader(db).ProbeAsync(ct);
        return snapshot != null && snapshot.Signature == checkpoint.SourceSignature &&
            checkpoint.CapturedThroughVersion >= snapshot.MinimumValidVersion &&
            checkpoint.CapturedThroughVersion == snapshot.CurrentVersion ? checkpoint : null;
    }

    internal static bool CoversSweep(SearchCaptureCheckpoint checkpoint, long? sweepStartVersion) =>
        checkpoint != null && sweepStartVersion.HasValue && sweepStartVersion.Value > checkpoint.RequiredSweepAfterVersion;
}
