using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Data;
using BonakMarket.Data.Caching;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

// CT capture is independent of Elasticsearch and uses the existing dirty queue.
// A checkpoint, owner updates and dirty revisions commit atomically.
internal sealed class CaptureCoordinator(SmartDbContext db, IConfiguration configuration, SearchBuildStore builds,
    CaptureSourceReader source, CaptureReferenceReader references, SearchWorkStore work)
{
    private const int BootstrapPageSize = 500;

    public ILogger Logger { get; set; } = NullLogger.Instance;

    // True means a further bounded page can be attempted in this scheduler slot.
    internal async Task<bool> RunAsync(CancellationToken ct)
    {
        if (!CaptureConfiguration.TryGetEpoch(configuration, out var epoch))
            return false;

        builds.EnsureClean();
        string indexNamespace = configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"];
        ProductIndexGeneration.ValidateNamespace(indexNamespace);

        // SQL Server's recommended consistent boundary for CT enumeration.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Snapshot, ct);
        try
        {
            var snapshot = await source.ProbeAsync(ct);
            var build = await builds.ReadAsync(ct);
            if (build == null)
                return false;

            var checkpoint = await db.Set<SearchCaptureCheckpoint>().AsNoCaching()
                .SingleOrDefaultAsync(x => x.IndexNamespace == indexNamespace && x.CoverageEpoch == epoch, ct);
            // The previous whole-window limit did not stage or advance anything.
            // It is safe to retry that specific legacy fault from its unchanged
            // checkpoint after verifying the original epoch/retention/signature.
            if (checkpoint?.FailureCode != null && checkpoint.FailureCode != "source_window_overflow")
                return false;

            if (snapshot == null)
            {
                if (checkpoint != null)
                {
                    Fault(checkpoint, "source_capability_unavailable");
                    await SaveAsync();
                }
                return false;
            }

            if (checkpoint == null)
            {
                // New epoch is explicit configuration, never an automatic recovery.
                checkpoint = new SearchCaptureCheckpoint
                {
                    IndexNamespace = indexNamespace,
                    CoverageEpoch = epoch,
                    SourceSignature = snapshot.Signature,
                    CapturedThroughVersion = snapshot.CurrentVersion,
                    BootstrapKind = (int)CaptureSourceKind.Category,
                    RequiredSweepAfterVersion = build.SourceVersion,
                    UpdatedOnUtc = DateTime.UtcNow
                };
                db.Set<SearchCaptureCheckpoint>().Add(checkpoint);
            }

            if (checkpoint.SourceSignature != snapshot.Signature ||
                checkpoint.CapturedThroughVersion < snapshot.MinimumValidVersion ||
                checkpoint.CapturedThroughVersion > snapshot.CurrentVersion)
            {
                Fault(checkpoint, "source_boundary_invalid");
            }
            else if (!CaptureWindow.IsValid(checkpoint, snapshot.CurrentVersion))
            {
                Fault(checkpoint, "source_window_invalid");
            }
            else if (!checkpoint.BootstrapComplete)
            {
                if (checkpoint.CapturedThroughVersion != snapshot.CurrentVersion)
                    Fault(checkpoint, "bootstrap_source_changed");
                else
                    await BootstrapAsync(checkpoint, build.SourceVersion, ct);
            }
            else if (checkpoint.WindowThroughVersion.HasValue ||
                checkpoint.CapturedThroughVersion != snapshot.CurrentVersion)
            {
                checkpoint.FailureCode = null;
                if (!checkpoint.WindowThroughVersion.HasValue)
                    CaptureWindow.Open(checkpoint, snapshot.CurrentVersion);

                await CapturePageAsync(checkpoint, snapshot.CurrentVersion, ct);
            }
            else if (checkpoint.ProjectionFenceEstablished)
            {
                // Idle source is already covered; no unnecessary writes.
                return false;
            }

            // Existing epochs and maintenance projections require one new full
            // sweep before the first fenced read can become customer-visible.
            if (checkpoint.BootstrapComplete && CaptureWindow.IsClosed(checkpoint) &&
                checkpoint.FailureCode == null && checkpoint.CapturedThroughVersion == snapshot.CurrentVersion &&
                !checkpoint.ProjectionFenceEstablished)
            {
                // A different epoch may have observed source states not present
                // in an older owner map. Never keep two established epochs.
                await CaptureProjectionFence.InvalidateOtherEpochsAsync(db, indexNamespace, epoch, build.SourceVersion, ct);
                CaptureProjectionFence.Establish(checkpoint, build.SourceVersion);
            }

            await SaveAsync();
            return checkpoint.FailureCode == null &&
                (!checkpoint.BootstrapComplete || checkpoint.WindowThroughVersion.HasValue ||
                    checkpoint.CapturedThroughVersion < snapshot.CurrentVersion);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }

        async Task SaveAsync()
        {
            ct.ThrowIfCancellationRequested();
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }

    private async Task BootstrapAsync(SearchCaptureCheckpoint checkpoint, long sourceVersion, CancellationToken ct)
    {
        if (checkpoint.BootstrapKind is < (int)CaptureSourceKind.Category or > (int)CaptureSourceKind.Store ||
            checkpoint.BootstrapCursor < 0)
        {
            Fault(checkpoint, "bootstrap_cursor_invalid");
            return;
        }

        var kind = (CaptureSourceKind)checkpoint.BootstrapKind;
        var page = await references.ReadPageAsync(kind, checkpoint.BootstrapCursor, BootstrapPageSize, ct);
        if (page.Any(x => x.RowId <= checkpoint.BootstrapCursor || x.ProductId <= 0) ||
            !page.Select(x => x.RowId).SequenceEqual(page.Select(x => x.RowId).Distinct().OrderBy(x => x)))
        {
            Fault(checkpoint, "bootstrap_reference_invalid");
            return;
        }

        foreach (var item in page)
            db.Set<SearchReferenceOwner>().Add(CreateOwner(checkpoint, kind, item));

        if (page.Length < BootstrapPageSize)
        {
            checkpoint.BootstrapCursor = 0;
            if (kind == CaptureSourceKind.Store)
            {
                checkpoint.BootstrapKind = 0;
                checkpoint.BootstrapComplete = true;
                checkpoint.ProductColumnMaskSafe = true;
                // No prior index content is trusted until a later full sweep
                // has observed the complete SQL and concrete-index key space.
                checkpoint.RequiredSweepAfterVersion = sourceVersion;
            }
            else
            {
                checkpoint.BootstrapKind++;
            }
        }
        else
        {
            checkpoint.BootstrapCursor = page[^1].RowId;
        }

        checkpoint.UpdatedOnUtc = DateTime.UtcNow;
    }

    private async Task CapturePageAsync(SearchCaptureCheckpoint checkpoint, long currentSourceVersion, CancellationToken ct)
    {
        var table = CaptureSourceModel.GetTables(db)[checkpoint.WindowSourceKind];
        var rows = await source.ReadChangesAsync(table, checkpoint.CapturedThroughVersion,
            checkpoint.WindowThroughVersion.Value, checkpoint.WindowCursorVersion,
            checkpoint.WindowCursorRowId, checkpoint.ProjectionFenceEstablished && checkpoint.ProductColumnMaskSafe, ct);
        if (rows.Length > CaptureSourceReader.PageSize ||
            rows.Select(x => x.RowId).Distinct().Count() != rows.Length)
            throw new InvalidOperationException("The change tracking page is invalid.");

        if (rows.Length != 0)
        {
            int[] ids = rows.Select(x => x.RowId).OrderBy(x => x).ToArray();
            var dirty = new HashSet<int>();
            if (table.Kind == CaptureSourceKind.Product)
                dirty.UnionWith(rows.Where(x => x.AffectsProjection).Select(x => x.RowId));
            else
                await StageReferencesAsync(checkpoint, table.Kind, ids, dirty, ct);

            // Two owners per changed row, up to 1,000 unique product IDs.
            foreach (var batch in dirty.OrderBy(x => x).Chunk(500))
                await work.MarkDirtyAsync(batch, ct);
        }

        if (rows.Length == CaptureSourceReader.PageSize)
        {
            CaptureWindow.Advance(checkpoint, rows[^1]);
        }
        else
        {
            // Every projection now requires a closed, current captured boundary.
            // No intermediate owner or transient product can be published by an
            // index writer. Old/final owner revisions cover each stable boundary.
            if (CaptureWindow.FinishSource(checkpoint))
                CaptureProductMaskPolicy.RecordCompletedWindow(checkpoint, currentSourceVersion);
        }

        checkpoint.UpdatedOnUtc = DateTime.UtcNow;
    }

    private async Task StageReferencesAsync(SearchCaptureCheckpoint checkpoint, CaptureSourceKind kind,
        int[] ids, HashSet<int> dirty, CancellationToken ct)
    {
        var existing = await db.Set<SearchReferenceOwner>().AsNoCaching()
            .Where(x => x.IndexNamespace == checkpoint.IndexNamespace && x.CoverageEpoch == checkpoint.CoverageEpoch &&
                x.SourceKind == (int)kind && ids.Contains(x.SourceRowId)).ToArrayAsync(ct);
        var current = await references.ReadCurrentAsync(kind, ids, ct);
        if (current.Any(x => x.ProductId <= 0 || !ids.Contains(x.RowId)) ||
            existing.Any(x => x.ProductId <= 0))
            throw new InvalidOperationException("The reference ownership state is invalid.");

        var oldById = existing.ToDictionary(x => x.SourceRowId);
        var newById = current.ToDictionary(x => x.RowId);
        foreach (int id in ids)
        {
            oldById.TryGetValue(id, out var old);
            newById.TryGetValue(id, out var next);
            if (old != null)
                dirty.Add(old.ProductId);
            if (next != null)
                dirty.Add(next.ProductId);

            if (old == null && next != null)
                db.Set<SearchReferenceOwner>().Add(CreateOwner(checkpoint, kind, next));
            else if (old != null && next == null)
                db.Set<SearchReferenceOwner>().Remove(old);
            else if (old != null)
                old.ProductId = next.ProductId;
        }
    }

    private static SearchReferenceOwner CreateOwner(SearchCaptureCheckpoint checkpoint,
        CaptureSourceKind kind, CaptureReference item) => new()
    {
        IndexNamespace = checkpoint.IndexNamespace,
        CoverageEpoch = checkpoint.CoverageEpoch,
        SourceKind = (int)kind,
        SourceRowId = item.RowId,
        ProductId = item.ProductId
    };

    private void Fault(SearchCaptureCheckpoint checkpoint, string code)
    {
        checkpoint.FailureCode = code;
        checkpoint.UpdatedOnUtc = DateTime.UtcNow;
        Logger.LogWarning("Source capture is blocked: {FailureCode}.", code);
    }
}
