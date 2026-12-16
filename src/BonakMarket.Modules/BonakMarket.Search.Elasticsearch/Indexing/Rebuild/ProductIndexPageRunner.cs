using System;
using System.Data;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Documents;
using BonakMarket.Threading;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// One page per call. No scheduled execution or activation until durable
// ownership, checkpoints and catch-up are implemented.
internal sealed class ProductIndexPageRunner(SmartDbContext db,
    ProductIndexProjection projection, ProductIndexBulkWriter writer, IDistributedLockProvider locks)
{
    internal async Task<int> GetHighWaterProductIdAsync(CancellationToken ct)
    {
        return await db.Set<Product>().AsNoTracking().MaxAsync(x => (int?)x.Id, ct) ?? 0;
    }

    internal async Task<ProductIndexPageResult> RunAsync(ProductIndexGeneration generation, int languageId,
        int afterProductId, int highWaterProductId, int batchSize, long sourceVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(generation);
        ArgumentOutOfRangeException.ThrowIfNegative(highWaterProductId);
        ArgumentOutOfRangeException.ThrowIfNegative(afterProductId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(afterProductId, highWaterProductId);

        // The native default lock is process-local, not a distributed fence.
        // A durable cross-instance ownership gate is required before scheduling.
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
            documents = await projection.ReadPageAsync(languageId, afterProductId,
                highWaterProductId, batchSize, sourceVersion, ct);
            await transaction.CommitAsync(ct);
        }

        if (documents.Count == 0)
            return new ProductIndexPageResult(afterProductId, 0, true, Array.Empty<BulkItemFailure>());

        var result = await writer.WriteAsync(generation, documents, ct);
        if (!result.IsComplete(documents.Count))
            return new ProductIndexPageResult(afterProductId, result.Acknowledged, false, result.Failures);

        var last = documents[^1].ProductId;
        return new ProductIndexPageResult(last, result.Acknowledged,
            last == highWaterProductId || documents.Count < batchSize, result.Failures);
    }
}
