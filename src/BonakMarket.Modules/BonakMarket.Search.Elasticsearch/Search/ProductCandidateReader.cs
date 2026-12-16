using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Transport;
using Microsoft.Extensions.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Services;
using BonakMarket.Search.Elasticsearch.Search.Synonyms;

namespace BonakMarket.Search.Elasticsearch.Search;

// Inactive-generation diagnostic/prototype reader, not a registered native
// search provider or public endpoint. Readiness and SQL candidate composition
// must be implemented before any customer traffic is allowed.
internal sealed class ProductCandidateReader(ElasticsearchConnection connection, IConfiguration configuration, SynonymStore synonyms)
{
    private static readonly TimeSpan RequestBudget = TimeSpan.FromMilliseconds(750);

    internal async Task<ProductCandidateResult> ReadAsync(ProductIndexGeneration generation,
        ProductCandidateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(generation);
        ct.ThrowIfCancellationRequested();
        if (!string.Equals(generation.IndexNamespace, configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"],
                StringComparison.Ordinal) || System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("The candidate search scope is invalid.");

        var body = ProductCandidateQuery.TryCreate(request);
        if (body == null || request.StoreId < 0)
            return ProductCandidateResult.Empty(ProductCandidateStatus.Unsupported);

        var client = connection.Client;
        if (client == null)
            return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(RequestBudget);
        try
        {
            // SQL policy lookup and the external query share one end-to-end budget.
            // The scope must be derived from trusted storefront context in phase 9.
            if (request.StoreId > 0 && SynonymPolicy.TryNormalize(request.Term, out _))
            {
                var snapshot = await synonyms.ReadAsync(request.StoreId, request.LanguageId, budget.Token);
                if (snapshot == null)
                    return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);
                body = ProductCandidateQuery.TryCreate(request, snapshot);
                ct.ThrowIfCancellationRequested();
                budget.Token.ThrowIfCancellationRequested();
            }

            var response = await client.Transport.RequestAsync<StringResponse>(
                new EndpointPath(Elastic.Transport.HttpMethod.POST,
                    $"/{generation.Name}/_search?allow_partial_search_results=false&filter_path=timed_out,terminated_early,_shards,hits.total,hits.hits._id,hits.hits._index,hits.hits._score,hits.hits.fields"),
                PostData.String(body), null, new RequestConfiguration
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
                return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);

            var result = ParseResponse(generation.Name, request.LanguageId, response.Body);
            ct.ThrowIfCancellationRequested();
            budget.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);
        }
        catch (Exception ex) when (ex is HttpRequestException or DbException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);
        }
    }

    internal static ProductCandidateResult ParseResponse(string indexName, int languageId, string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            var shards = root.GetProperty("_shards");
            int totalShards = shards.GetProperty("total").GetInt32();
            if (root.GetProperty("timed_out").GetBoolean() ||
                (root.TryGetProperty("terminated_early", out var terminated) && terminated.GetBoolean()) ||
                totalShards <= 0 || shards.GetProperty("failed").GetInt32() != 0 ||
                shards.GetProperty("successful").GetInt32() != totalShards)
                return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);

            var hits = root.GetProperty("hits");
            var total = hits.GetProperty("total");
            long count = total.GetProperty("value").GetInt64();
            string relation = total.GetProperty("relation").GetString();
            if (count < 0 || (relation != "eq" && relation != "gte"))
                return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);

            // Never expose a partial hit set, even if it could fill the requested
            // storefront page. Filtering/facets/counting would become incorrect.
            if (relation == "gte" || count > ProductCandidateQuery.MaxCandidates)
                return ProductCandidateResult.Empty(ProductCandidateStatus.Overflow);

            var items = hits.GetProperty("hits");
            if (items.GetArrayLength() != count)
                return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);

            var result = new List<ProductCandidateHit>((int)count);
            var ids = new HashSet<int>();
            foreach (var item in items.EnumerateArray())
            {
                var fields = item.GetProperty("fields");
                var productValues = fields.GetProperty("productId");
                var languageValues = fields.GetProperty("languageId");
                if (productValues.GetArrayLength() != 1 || languageValues.GetArrayLength() != 1)
                    return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);

                int id = productValues[0].GetInt32();
                double score = item.GetProperty("_score").GetDouble();
                string documentId = id.ToString(CultureInfo.InvariantCulture) + ":" +
                    languageId.ToString(CultureInfo.InvariantCulture);
                if (id <= 0 || languageValues[0].GetInt32() != languageId || !ids.Add(id) ||
                    item.GetProperty("_id").GetString() != documentId ||
                    item.GetProperty("_index").GetString() != indexName || !ProductMatchRanking.IsValidScore(score))
                    return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);

                var hit = new ProductCandidateHit(id, score);
                if (result.Count > 0 && !ProductMatchRanking.IsStrictlyOrdered(result[^1], hit))
                    return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);

                result.Add(hit);
            }

            return new ProductCandidateResult(ProductCandidateStatus.Complete, result.AsReadOnly());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or
            OverflowException or InvalidOperationException or ArgumentException)
        {
            // No remote response or raw query text escapes this boundary.
            return ProductCandidateResult.Empty(ProductCandidateStatus.Unavailable);
        }
    }
}
