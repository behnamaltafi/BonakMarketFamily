using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Transport;
using Microsoft.Extensions.Configuration;
using BonakMarket.Search.Elasticsearch.Documents;
using BonakMarket.Search.Elasticsearch.Services;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Writes only to a previously provisioned concrete generation. The indexing key
// must have no auto_configure, create_index, manage or alias privileges.
internal sealed class ProductIndexBulkWriter(ElasticsearchConnection connection, IConfiguration configuration)
{
    private const int MaxBatchDocuments = 500;
    private const int MaxPayloadBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan RequestBudget = TimeSpan.FromSeconds(30);

    internal async Task<BulkWriteResult> WriteAsync(ProductIndexGeneration generation,
        IReadOnlyList<ProductIndexDocument> documents, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(generation);
        ArgumentNullException.ThrowIfNull(documents);
        if (!string.Equals(generation.IndexNamespace, configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"], StringComparison.Ordinal))
            throw new InvalidOperationException("The index generation is outside the configured namespace.");
        if (System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("External index writes must not run in an ambient transaction.");
        ArgumentOutOfRangeException.ThrowIfGreaterThan(documents.Count, MaxBatchDocuments);
        ct.ThrowIfCancellationRequested();

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            if (document == null || document.ProductId <= 0 || document.LanguageId <= 0 || document.UpdatedVersion <= 0 ||
                !ids.Add(document.DocumentId))
                throw new ArgumentException("Invalid or duplicate index document identity.");
        }

        if (documents.Count == 0)
            return new BulkWriteResult(0, Array.Empty<BulkItemFailure>());

        var client = connection.IndexingClient ??
            throw new InvalidOperationException("The index writer connection is not configured.");

        var acknowledged = 0;
        var pending = new List<ProductIndexDocument>();
        var payload = new StringBuilder();
        var bytes = 0;
        foreach (var document in documents)
        {
            ct.ThrowIfCancellationRequested();
            // Strict external versioning prevents older or equal-version writes from
            // overwriting newer content. Conflicts are not silently acknowledged.
            var metadata = JsonSerializer.Serialize(new
            {
                index = new { _id = document.DocumentId, version = document.UpdatedVersion, version_type = "external" }
            });
            var body = JsonSerializer.Serialize(document);
            var size = Encoding.UTF8.GetByteCount(metadata) + Encoding.UTF8.GetByteCount(body) + 2;
            if (size > MaxPayloadBytes)
                throw new InvalidOperationException("An index document exceeds the bulk payload limit.");

            if (bytes + size > MaxPayloadBytes)
            {
                var chunk = await SendAsync(pending, payload.ToString());
                acknowledged += chunk.Acknowledged;
                if (!chunk.IsComplete(pending.Count))
                    return new BulkWriteResult(acknowledged, chunk.Failures);
                pending.Clear();
                payload.Clear();
                bytes = 0;
            }

            payload.Append(metadata).Append('\n').Append(body).Append('\n');
            pending.Add(document);
            bytes += size;
        }

        if (pending.Count > 0)
        {
            var chunk = await SendAsync(pending, payload.ToString());
            acknowledged += chunk.Acknowledged;
            return new BulkWriteResult(acknowledged, chunk.Failures);
        }

        return new BulkWriteResult(acknowledged, Array.Empty<BulkItemFailure>());

        async Task<BulkWriteResult> SendAsync(IReadOnlyList<ProductIndexDocument> batch, string ndjson)
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(RequestBudget);
            var path = new EndpointPath(Elastic.Transport.HttpMethod.POST,
                $"/{generation.Name}/_bulk?refresh=false&filter_path=errors,items.index._id,items.index._index,items.index.status,items.index._version");
            var response = await client.Transport.RequestAsync<StringResponse>(path, PostData.String(ndjson),
                null, new RequestConfiguration
                {
                    ContentType = "application/x-ndjson",
                    Accept = "application/json",
                    RequestTimeout = RequestBudget,
                    MaxRetries = 0,
                    MaxRetryTimeout = RequestBudget,
                    DisableDirectStreaming = false
                }, budget.Token);
            ct.ThrowIfCancellationRequested();
            budget.Token.ThrowIfCancellationRequested();
            if (response.ApiCallDetails?.HasSuccessfulStatusCode != true ||
                response.ApiCallDetails.HasExpectedContentType != true ||
                string.IsNullOrEmpty(response.Body))
                throw new InvalidOperationException("The bulk request was not acknowledged.");

            return ParseResponse(generation.Name, batch, response.Body);
        }
    }

    // Refresh once per bounded generation batch, not once per document/language.
    // Indexing key needs namespace-scoped maintenance, never alias/manage rights.
    internal async Task RefreshAsync(ProductIndexGeneration generation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(generation);
        if (!string.Equals(generation.IndexNamespace, configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"], StringComparison.Ordinal) ||
            System.Transactions.Transaction.Current != null)
            throw new InvalidOperationException("The index refresh scope is invalid.");

        var client = connection.IndexingClient ??
            throw new InvalidOperationException("The index writer connection is not configured.");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(RequestBudget);
        var response = await client.Transport.RequestAsync<StringResponse>(
            new EndpointPath(Elastic.Transport.HttpMethod.POST, $"/{generation.Name}/_refresh?filter_path=_shards"),
            null, null, new RequestConfiguration
            {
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
            throw new InvalidOperationException("The index refresh was not acknowledged.");

        ProductIndexAliasTransport.ValidateRefreshResponse(response.Body);
    }

    internal static BulkWriteResult ParseResponse(string expectedIndex,
        IReadOnlyList<ProductIndexDocument> documents, string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            var errors = root.GetProperty("errors").GetBoolean();
            var items = root.GetProperty("items");
            if (items.GetArrayLength() != documents.Count)
                throw new InvalidOperationException("The bulk response item count is invalid.");

            var failures = new List<BulkItemFailure>();
            var acknowledged = 0;
            for (var i = 0; i < documents.Count; i++)
            {
                var item = items[i].GetProperty("index");
                var document = documents[i];
                if (item.GetProperty("_id").GetString() != document.DocumentId ||
                    item.GetProperty("_index").GetString() != expectedIndex)
                    throw new InvalidOperationException("The bulk response document identity is invalid.");

                var status = item.GetProperty("status").GetInt32();
                if (status is 200 or 201)
                {
                    if (item.GetProperty("_version").GetInt64() != document.UpdatedVersion)
                        throw new InvalidOperationException("The bulk response document version is invalid.");
                    acknowledged++;
                }
                else
                {
                    failures.Add(new BulkItemFailure(document.DocumentId, status));
                }
            }

            if (errors != (failures.Count > 0))
                throw new InvalidOperationException("The bulk response error flag is inconsistent.");

            return new BulkWriteResult(acknowledged, failures);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or OverflowException)
        {
            // Do not attach the original exception: it may contain remote response data.
            throw new InvalidOperationException("The bulk response format is invalid.");
        }
    }
}
