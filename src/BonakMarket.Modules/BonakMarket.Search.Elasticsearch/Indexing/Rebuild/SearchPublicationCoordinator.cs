using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Configuration;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Domain;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Alias-only lifecycle. Customer routing stays disabled until the independent
// freshness/readiness policy and failure gates are proven.
internal sealed class SearchPublicationCoordinator(SearchPublicationStore publication,
    SearchBuildStore builds, ProductIndexAliasTransport aliases, ISettingFactory settings)
{
    internal async Task PublishAsync(Guid generationId, long sourceVersion, Guid target, CancellationToken ct)
    {
        var policy = await settings.LoadSettingsAsync<ElasticsearchSearchSettings>(0);
        if (!policy.IncrementalProcessingEnabled || !policy.ReconciliationEnabled || !policy.ChangeCaptureEnabled)
            throw new InvalidOperationException("Index synchronization settings are incomplete.");

        var operation = await publication.ReserveAsync(generationId, sourceVersion, target, ct);
        // A preflight failure can abandon only an undispatched operation. If
        // dispatch is ambiguous, never clear the intent or send a second mutation.
        try
        {
            var before = await aliases.ReadAsync(ct);
            if (before.Active?.Id != operation.ActiveGenerationId ||
                before.Previous?.Id != operation.PreviousGenerationId)
                throw new InvalidOperationException("The managed aliases do not match the confirmed roles.");

            foreach (var generation in new BuildClaim(operation, Guid.Empty).SynchronizationTargets())
                await aliases.RefreshAsync(generation, ct);

            if (!await publication.MarkDispatchedAsync(operation, ct))
                throw new InvalidOperationException("Publication dispatch could not be reserved.");

            await aliases.SwitchAsync(ToGeneration(operation, operation.ActiveGenerationId),
                ToGeneration(operation, operation.PreviousGenerationId),
                ToGeneration(operation, operation.PublicationTargetGenerationId), ct);
            if (!await publication.ConfirmAsync(operation, ct))
                throw new InvalidOperationException("The publication confirmation was lost.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The durable operation is recoverable after caller cancellation.
            throw;
        }
        catch
        {
            // Compare-and-set means a dispatched operation is not cleared here.
            await publication.AbandonUndispatchedAsync(operation, ct);
            throw new InvalidOperationException("The index publication could not be confirmed.");
        }
    }

    internal async Task RecoverAsync(Guid operationId, CancellationToken ct)
    {
        var operation = await builds.ReadAsync(ct);
        if (operationId == Guid.Empty || operation?.PublicationOperationId != operationId)
            throw new InvalidOperationException("The publication identity changed.");

        if (!operation.PublicationDispatchedOnUtc.HasValue)
        {
            if (!await publication.AbandonUndispatchedAsync(operation, ct))
                throw new InvalidOperationException("The publication state changed.");
            return;
        }

        // Recovery never sends an alias mutation. An unchanged or unexpected
        // topology is ambiguous until an operator establishes request quiescence.
        var observed = await aliases.ReadAsync(ct);
        if (observed.Active?.Id != operation.PublicationTargetGenerationId ||
            observed.Previous?.Id != operation.ActiveGenerationId)
            throw new InvalidOperationException("The dispatched publication remains unresolved.");

        if (!await publication.ConfirmAsync(operation, ct))
            throw new InvalidOperationException("The publication state changed.");
    }

    private static ProductIndexGeneration ToGeneration(SearchIndexBuild operation, Guid? id) =>
        id.HasValue ? ProductIndexGeneration.FromId(operation.IndexNamespace, id.Value) : null;
}
