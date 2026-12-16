using System;
using System.Data;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Documents;
using BonakMarket.Threading;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Baseline and affected-ID batches share admission, transactional reads and the writer.
// Baseline execution is fenced by the durable coordinator; incremental dispatch remains unwired.
internal sealed class ProductIndexPageRunner(SmartDbContext db,
    ProductIndexProjection projection, ProductIndexBulkWriter writer, IDistributedLockProvider locks, SearchBuildStore store)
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

        var (documents, result) = await ExecuteAsync(generation, token =>
            projection.ReadPageAsync(languageId, afterProductId, highWaterProductId, batchSize, sourceVersion, token), ct, claim);

        if (documents.Count == 0)
            return new ProductIndexPageResult(afterProductId, 0, true, Array.Empty<BulkItemFailure>());
        if (!result.IsComplete(documents.Count))
            return new ProductIndexPageResult(afterProductId, result.Acknowledged, false, result.Failures);

        var last = documents[^1].ProductId;
        return new ProductIndexPageResult(last, result.Acknowledged,
            last == highWaterProductId || documents.Count < batchSize, result.Failures);
    }

    // Call only with a durable, newly reserved monotonic version from the future
    // coordinator. This method does not claim messages or advance a checkpoint.
    internal async Task<BulkWriteResult> ApplyChangesAsync(ProductIndexGeneration generation, int languageId,
        IReadOnlyList<int> productIds, long sourceVersion, CancellationToken ct)
    {
        var (_, result) = await ExecuteAsync(generation, token =>
            projection.ReadChangesAsync(languageId, productIds, sourceVersion, token), ct);
        return result;
    }

    private async Task<(IReadOnlyList<ProductIndexDocument> Documents, BulkWriteResult Result)> ExecuteAsync(
        ProductIndexGeneration generation,
        Func<CancellationToken, Task<IReadOnlyList<ProductIndexDocument>>> read, CancellationToken ct, BuildClaim claim = null)
    {
        ArgumentNullException.ThrowIfNull(generation);
        ct.ThrowIfCancellationRequested();

        // The native default lock is process-local, not a distributed fence.
        // The SQL build lease is the cross-instance fence for baseline work.
        await using var handle = await locks.GetLock("BonakMarket:Search:Build:" + generation.IndexNamespace)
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
            if (claim != null && !await store.IsPageOwnedAsync(claim, ct))
                throw new InvalidOperationException("The index page lease was lost.");
            documents = await read(ct);
            await transaction.CommitAsync(ct);
        }

        ct.ThrowIfCancellationRequested();
        if (claim != null && !await store.IsPageOwnedAsync(claim, ct))
            throw new InvalidOperationException("The index page lease was lost.");
        var result = await writer.WriteAsync(generation, documents, ct);
        return (documents, result);
    }
}
