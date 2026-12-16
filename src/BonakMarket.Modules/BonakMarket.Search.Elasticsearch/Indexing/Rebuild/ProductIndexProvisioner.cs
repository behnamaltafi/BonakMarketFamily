using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Transport;
using Microsoft.Extensions.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Services;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

internal sealed class ProductIndexProvisioner(ElasticsearchConnection connection, IConfiguration configuration)
{
    internal async Task CreateAsync(ProductIndexGeneration generation, int shards, int replicas, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("Index provisioning must not run in an ambient transaction.");
        ArgumentNullException.ThrowIfNull(generation);
        if (!string.Equals(generation.IndexNamespace, configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"], StringComparison.Ordinal))
            throw new InvalidOperationException("The index generation is outside the configured namespace.");
        var schema = ProductIndexSchema.CreateJson(shards, replicas);
        var client = connection.ProvisioningClient ??
            throw new InvalidOperationException("The index provisioning connection is not configured.");

        var timeout = TimeSpan.FromSeconds(45);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(timeout);
        var response = await client.Transport.RequestAsync<StringResponse>(
            new EndpointPath(Elastic.Transport.HttpMethod.PUT, $"/{generation.Name}?wait_for_active_shards=1&timeout=30s"),
            PostData.String(schema), null, new RequestConfiguration
            {
                ContentType = "application/json",
                Accept = "application/json",
                RequestTimeout = timeout,
                MaxRetries = 0,
                MaxRetryTimeout = timeout,
                DisableDirectStreaming = false
            }, budget.Token);
        ct.ThrowIfCancellationRequested();
        budget.Token.ThrowIfCancellationRequested();
        if (response.ApiCallDetails?.HasSuccessfulStatusCode != true ||
            response.ApiCallDetails.HasExpectedContentType != true ||
            string.IsNullOrEmpty(response.Body))
            throw new InvalidOperationException("The new product index was not acknowledged.");

        // Ambiguous creation is not adopted automatically. It remains an inactive
        // orphan to be reviewed by the future generation management workflow.
        using var json = JsonDocument.Parse(response.Body);
        var root = json.RootElement;
        if (!root.GetProperty("acknowledged").GetBoolean() ||
            !root.GetProperty("shards_acknowledged").GetBoolean() ||
            root.GetProperty("index").GetString() != generation.Name)
            throw new InvalidOperationException("The new product index is not ready for writing.");
    }
}
