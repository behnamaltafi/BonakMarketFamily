using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

internal sealed class SearchBuildCoordinator(SearchBuildStore store, ProductIndexProvisioner provisioner,
    ProductIndexPageRunner runner)
{
    internal async Task<Guid> StartAsync(int shards, int replicas, CancellationToken ct, Guid? expectedGenerationId = null)
    {
        // Validate configuration before reserving a durable generation.
        ProductIndexSchema.CreateJson(shards, replicas);
        var claim = await store.ReserveAsync(ct, expectedGenerationId);
        try
        {
            await provisioner.CreateAsync(claim.Generation, shards, replicas, ct);
            if (!await store.FinishProvisioningAsync(claim, true, ct))
                throw new InvalidOperationException("The index provisioning lease was lost.");
            return claim.Generation.Id;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // An ambiguous provision remains non-routable. Do not blindly recreate.
            throw;
        }
        catch
        {
            await store.FinishProvisioningAsync(claim, false, ct);
            throw new InvalidOperationException("The inactive index could not be provisioned.");
        }
    }

    internal async Task<bool> RunNextPageAsync(CancellationToken ct)
    {
        var claim = await store.TryClaimPageAsync(ct);
        if (claim == null)
            return false;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            int[] languages = SearchBuildStore.ReadLanguages(claim.Build);
            var page = await runner.RunClaimedPageAsync(claim, languages[claim.Build.LanguageOffset], 500, budget.Token);
            if (page.Failures.Count != 0)
            {
                throw new InvalidOperationException("An index bulk item failed.");
            }

            budget.Token.ThrowIfCancellationRequested();
            return await store.CompletePageAsync(claim, page, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Recovery claims a higher version after lease expiry.
            throw;
        }
        catch (ProjectionDeferredException)
        {
            ct.ThrowIfCancellationRequested();
            await store.DeferProjectionAsync(claim, ct);
            return false;
        }
        catch
        {
            await store.FailPageAsync(claim, ct);
            throw new InvalidOperationException("The inactive index page failed.");
        }
    }
}
