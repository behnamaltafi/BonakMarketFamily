using System;
using System.Data;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;
using BonakMarket.Core.Data;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Documents;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Threading;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Baseline and affected-ID batches share admission, transactional reads and the writer.
// Both paths are fenced by the same durable coordinator and version allocator.
internal sealed class ProductIndexPageRunner(SmartDbContext db,
    ProductIndexProjection projection, ProductIndexBulkWriter writer, IDistributedLockProvider locks, SearchBuildStore store,
    IConfiguration configuration)
{
    internal async Task<ProductIndexPageResult> RunClaimedPageAsync(BuildClaim claim, int languageId, int batchSize, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(claim);
        var generation = claim.Generation;
        int afterProductId = claim.Build.LastProductId;
        int highWaterProductId = claim.Build.HighWaterProductId;
        long sourceVersion = claim.Build.SourceVersion;
        ArgumentOutOfRangeException.ThrowIfNegative(highWaterProductId);
        ArgumentOutOfRangeException.ThrowIfNegative(afterProductId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(afterProductId, highWaterProductId);

        var (documents, result) = await ExecuteAsync(new[] { generation }, token =>
            projection.ReadPageAsync(languageId, afterProductId, highWaterProductId, batchSize, sourceVersion, token), claim, SearchIndexBuildState.Scanning, ct);

        if (documents.Count == 0)
            return new ProductIndexPageResult(afterProductId, 0, true, Array.Empty<BulkItemFailure>());
        if (!result.IsComplete(documents.Count))
            return new ProductIndexPageResult(afterProductId, result.Acknowledged, false, result.Failures);

        var last = documents[^1].ProductId;
        return new ProductIndexPageResult(last, result.Acknowledged,
            last == highWaterProductId || documents.Count < batchSize, result.Failures);
    }

    // This method does not acknowledge dirty revisions; the caller must complete
    // every language under the same claim before acknowledging the captured batch.
    internal async Task<BulkWriteResult> ApplyClaimedChangesAsync(BuildClaim claim, int languageId,
        IReadOnlyList<int> productIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(claim);
        var (_, result) = await ExecuteAsync(claim.SynchronizationTargets(), token =>
            projection.ReadChangesAsync(languageId, productIds, claim.Build.SourceVersion, token),
            claim, claim.Build.State, ct);
        return result;
    }

    private async Task<(IReadOnlyList<ProductIndexDocument> Documents, BulkWriteResult Result)> ExecuteAsync(
        IReadOnlyList<ProductIndexGeneration> generations,
        Func<CancellationToken, Task<IReadOnlyList<ProductIndexDocument>>> read, BuildClaim claim,
        SearchIndexBuildState state, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(generations);
        if (generations.Count is < 1 or > 3)
            throw new InvalidOperationException("The index write target count is invalid.");
        ct.ThrowIfCancellationRequested();

        // The native default lock is process-local, not a distributed fence.
        // The SQL build lease is the cross-instance fence for both indexing paths.
        await using var handle = await locks.GetLock("BonakMarket:Search:Build:" + claim.Build.IndexNamespace)
            .AcquireAsync(TimeSpan.Zero, ct);

        if (db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null ||
            db.ChangeTracker.HasChanges())
            throw new InvalidOperationException("Indexing requires a dedicated database scope.");

        // Each bounded read uses a serializable SQL transaction over its product and
        // related rows. No SQL transaction is held while calling Elasticsearch.
        IReadOnlyList<ProductIndexDocument> documents;
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            // Read the owned lease within the serializable snapshot before reading catalog data.
            // A competing claim cannot increment the version until this transaction releases its read lock.
            if (!await store.IsOwnedAsync(claim, state, ct))
                throw new InvalidOperationException("The index page lease was lost.");
            var boundary = await CaptureProjectionFence.BeforeReadAsync(db, configuration,
                claim.Build.IndexNamespace, claim.Build.SourceVersion, ct);
            documents = await read(ct);
            await CaptureProjectionFence.VerifyAfterReadAsync(db, configuration, boundary, claim.Build.IndexNamespace, ct);
            await transaction.CommitAsync(ct);
        }

        // Reuse the exact same committed projection and external version for
        // all independent indexes. Never acknowledge a partially written cohort.
        BulkWriteResult result = null;
        foreach (var generation in generations)
        {
            ct.ThrowIfCancellationRequested();
            if (!await store.IsOwnedAsync(claim, state, ct))
                throw new InvalidOperationException("The index page lease was lost.");
            result = await writer.WriteAsync(generation, documents, ct);
            if (!result.IsComplete(documents.Count))
                return (documents, result);
        }
        return (documents, result);
    }
}
