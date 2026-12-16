using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Transport;
using Microsoft.Extensions.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Services;

namespace BonakMarket.Search.Elasticsearch.Indexing.Synchronization;

// Enumerate live product identities only, across every language in the concrete
// generation. Do not fetch source text, customer data, scores or search results.
internal sealed class IndexedProductIdReader(ElasticsearchConnection connection, IConfiguration configuration)
{
    private static readonly TimeSpan RequestBudget = TimeSpan.FromSeconds(5);

    internal async Task<int[]> ReadNextAsync(ProductIndexGeneration generation, int cursor, int size, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(generation);
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, SearchReconciliationReader.BatchSize);
        if (!string.Equals(generation.IndexNamespace, configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"],
            StringComparison.Ordinal) || System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("The reconciliation index scope is invalid.");

        var client = connection.Client ??
            throw new InvalidOperationException("The reconciliation reader connection is not configured.");
        var body = JsonSerializer.Serialize(new
        {
            size = 0,
            track_total_hits = false,
            timeout = "4s",
            query = new
            {
                @bool = new
                {
                    filter = new object[]
                    {
                        new { range = new { productId = new { gt = cursor } } },
                        new { term = new { published = true } },
                        new { term = new { deleted = false } }
                    }
                }
            },
            aggs = new
            {
                products = new
                {
                    composite = new
                    {
                        size,
                        sources = new[] { new { product = new { terms = new { field = "productId", order = "asc" } } } }
                    }
                }
            }
        });

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(RequestBudget);
        var path = new EndpointPath(Elastic.Transport.HttpMethod.POST,
            $"/{generation.Name}/_search?allow_partial_search_results=false&filter_path=timed_out,_shards,aggregations.products.buckets");
        var response = await client.Transport.RequestAsync<StringResponse>(path, PostData.String(body),
            null, new RequestConfiguration
            {
                ContentType = "application/json",
                Accept = "application/json",
                RequestTimeout = RequestBudget,
                MaxRetryTimeout = RequestBudget,
                MaxRetries = 0,
                DisableDirectStreaming = false
            }, budget.Token);
        ct.ThrowIfCancellationRequested();
        budget.Token.ThrowIfCancellationRequested();
        if (response.ApiCallDetails?.HasSuccessfulStatusCode != true ||
            response.ApiCallDetails.HasExpectedContentType != true || string.IsNullOrEmpty(response.Body))
            throw new InvalidOperationException("The reconciliation index read failed.");

        return ParseResponse(response.Body, cursor, size);
    }

    internal static int[] ParseResponse(string body, int cursor, int size)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            var shards = root.GetProperty("_shards");
            int total = shards.GetProperty("total").GetInt32();
            if (root.GetProperty("timed_out").GetBoolean() || total <= 0 ||
                shards.GetProperty("failed").GetInt32() != 0 ||
                shards.GetProperty("successful").GetInt32() != total)
                throw new InvalidOperationException("The reconciliation index response is incomplete.");

            var buckets = root.GetProperty("aggregations").GetProperty("products").GetProperty("buckets");
            if (buckets.GetArrayLength() > size)
                throw new InvalidOperationException("The reconciliation index page exceeds its limit.");

            var ids = new List<int>(buckets.GetArrayLength());
            int previous = cursor;
            foreach (var bucket in buckets.EnumerateArray())
            {
                int id = bucket.GetProperty("key").GetProperty("product").GetInt32();
                if (id <= previous || bucket.GetProperty("doc_count").GetInt64() <= 0)
                    throw new InvalidOperationException("The reconciliation index page is invalid.");
                ids.Add(id);
                previous = id;
            }
            return ids.ToArray();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or OverflowException)
        {
            throw new InvalidOperationException("The reconciliation index response format is invalid.");
        }
    }
}
