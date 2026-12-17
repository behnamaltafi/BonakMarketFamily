using System;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Transport;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Services;

namespace BonakMarket.Search.Elasticsearch.Search.Storefront;

// Read-only key; never use the provisioning key for customer traffic.
internal sealed class ActiveProductGenerationSelector(ActiveGenerationReadiness readiness,
    ElasticsearchConnection connection, SearchRoutingPolicyReader policy) : IActiveProductGenerationSelector
{
    private static readonly TimeSpan AliasBudget = TimeSpan.FromMilliseconds(200);

    public async Task<ProductIndexGeneration> TrySelectAsync(int languageId, CancellationToken ct)
    {
        if (languageId <= 0)
            return null;
        return await InspectAsync(languageId, ct);
    }

    // Explicit admin diagnostic may inspect index evidence with customer routing
    // disabled. It does not write settings or certify production readiness.
    internal async Task<ProductIndexGeneration> InspectAsync(int? languageId, CancellationToken ct)
    {
        var generation = await readiness.ReadAsync(languageId, ct);
        if (generation == null)
            return null;

        var client = connection.Client;
        if (client == null)
            throw new InvalidOperationException("The read connection is unavailable.");

        string alias = $"bonak-products-{generation.IndexNamespace}-active";
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(AliasBudget);
        try
        {
            var response = await client.Transport.RequestAsync<StringResponse>(
                new EndpointPath(Elastic.Transport.HttpMethod.GET, $"/_alias/{alias}"), null, null,
                new RequestConfiguration
                {
                    Accept = "application/json",
                    RequestTimeout = AliasBudget,
                    MaxRetryTimeout = AliasBudget,
                    MaxRetries = 0,
                    DisableDirectStreaming = false
                }, budget.Token);
            ct.ThrowIfCancellationRequested();
            budget.Token.ThrowIfCancellationRequested();
            if (response.ApiCallDetails?.HasSuccessfulStatusCode != true ||
                response.ApiCallDetails.HasExpectedContentType != true || string.IsNullOrEmpty(response.Body))
                throw new InvalidOperationException("The active alias is unavailable.");

            var observed = ProductIndexAliasTransport.ParseTarget(response.Body, generation.IndexNamespace, alias);
            if (observed.Id != generation.Id)
                throw new InvalidOperationException("The active alias does not match its confirmed role.");

            return generation;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The active alias check exceeded its budget.");
        }
    }

    public async Task<bool> IsCurrentAsync(ProductIndexGeneration generation, CancellationToken ct)
    {
        if (!await policy.IsEnabledAsync(ct))
            return false;
        var current = await readiness.ReadAsync(null, ct);
        return current?.Id == generation.Id &&
            string.Equals(current.IndexNamespace, generation.IndexNamespace, StringComparison.Ordinal);
    }
}
