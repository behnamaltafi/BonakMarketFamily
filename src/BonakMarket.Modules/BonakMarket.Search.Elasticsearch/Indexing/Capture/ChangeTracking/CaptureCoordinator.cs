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

    internal async Task RunAsync(CancellationToken ct)
    {
        if (!CaptureConfiguration.TryGetEpoch(configuration, out var epoch))
            return;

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
                return;

            var checkpoint = await db.Set<SearchCaptureCheckpoint>().AsNoCaching()
                .SingleOrDefaultAsync(x => x.IndexNamespace == indexNamespace && x.CoverageEpoch == epoch, ct);
            if (checkpoint?.FailureCode != null)
                return;

            if (snapshot == null)
            {
                if (checkpoint != null)
                {
                    Fault(checkpoint, "source_capability_unavailable");
                    await SaveAsync();
                }
                return;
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
            else if (!checkpoint.BootstrapComplete)
            {
                if (checkpoint.CapturedThroughVersion != snapshot.CurrentVersion)
                    Fault(checkpoint, "bootstrap_source_changed");
                else
                    await BootstrapAsync(checkpoint, build.SourceVersion, ct);
            }
            else if (checkpoint.CapturedThroughVersion != snapshot.CurrentVersion)
            {
                await CaptureAsync(checkpoint, snapshot, build.SourceVersion, ct);
            }
            else
            {
                // Idle source is already covered; no unnecessary writes.
                return;
            }

            await SaveAsync();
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

    private async Task CaptureAsync(SearchCaptureCheckpoint checkpoint, CaptureSourceSnapshot snapshot,
        long sourceVersion, CancellationToken ct)
    {
        // Read the whole capped window before mutating anything. Never advance
        // a version while same-version keys in any table remain unenumerated.
        var changes = new Dictionary<CaptureSourceKind, CaptureSourceChange[]>();
        int total = 0;
        foreach (var table in CaptureSourceModel.GetTables(db))
        {
            var rows = await source.ReadChangesAsync(table, checkpoint.CapturedThroughVersion,
                snapshot.CurrentVersion, CaptureSourceReader.WindowLimit - total + 1, ct);
            total += rows.Length;
            if (total > CaptureSourceReader.WindowLimit)
            {
                Fault(checkpoint, "source_window_overflow");
                return;
            }
            changes.Add(table.Kind, rows);
        }

        var dirty = new HashSet<int>();
        bool requireSweep = false;
        foreach (var (kind, rows) in changes)
        {
            if (rows.Length == 0)
                continue;

            int[] ids = rows.Select(x => x.RowId).Distinct().OrderBy(x => x).ToArray();
            if (kind == CaptureSourceKind.Product)
            {
                dirty.UnionWith(ids);
                continue;
            }

            // CT coalesces intermediate changes. Even old + final owners may
            // omit an intermediate owner observed by a concurrent index writer.
            // Require a full later sweep for every related-table change window.
            requireSweep = true;
            var existing = await db.Set<SearchReferenceOwner>().AsNoCaching()
                .Where(x => x.IndexNamespace == checkpoint.IndexNamespace && x.CoverageEpoch == checkpoint.CoverageEpoch &&
                    x.SourceKind == (int)kind && ids.Contains(x.SourceRowId)).ToArrayAsync(ct);
            var current = await references.ReadCurrentAsync(kind, ids, ct);
            if (current.Any(x => x.ProductId <= 0 || !ids.Contains(x.RowId)) ||
                existing.Any(x => x.ProductId <= 0))
                throw new InvalidOperationException("The reference ownership state is invalid.");

            // Missing eligible prior owner is expected for unrelated rows or
            // a new reference: the complete stable map plus the mandatory full
            // sweep covers a coalesced or transient ownership change.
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

        // Two owners per changed row, so up to 1,000 unique product IDs; use
        // the existing queue's own 500-ID guard and a single SQL transaction.
        foreach (var batch in dirty.OrderBy(x => x).Chunk(500))
            await work.MarkDirtyAsync(batch, ct);

        if (requireSweep)
            checkpoint.RequiredSweepAfterVersion = Math.Max(checkpoint.RequiredSweepAfterVersion, sourceVersion);

        checkpoint.CapturedThroughVersion = snapshot.CurrentVersion;
        checkpoint.UpdatedOnUtc = DateTime.UtcNow;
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
