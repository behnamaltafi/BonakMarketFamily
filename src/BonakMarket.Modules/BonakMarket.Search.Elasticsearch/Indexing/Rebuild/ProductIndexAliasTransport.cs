using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Transport;
using Microsoft.Extensions.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Services;

namespace BonakMarket.Search.Elasticsearch.Indexing.Rebuild;

// Transport primitive only. The future durable lifecycle must serialize every
// alias mutation (including bootstrap and rollback), prove target freshness and
// recover ambiguous outcomes before invoking it. No controller or worker calls it.
internal sealed class ProductIndexAliasTransport(ElasticsearchConnection connection,
    IConfiguration configuration, SearchBuildStore builds)
{
    private static readonly TimeSpan RequestBudget = TimeSpan.FromSeconds(15);
    private string IndexNamespace => configuration["BonakMarket:Search:Elasticsearch:IndexNamespace"];
    private string ActiveAlias => $"bonak-products-{IndexNamespace}-active";
    private string PreviousAlias => $"bonak-products-{IndexNamespace}-previous";

    internal async Task<(ProductIndexGeneration Active, ProductIndexGeneration Previous)> ReadAsync(CancellationToken ct)
    {
        builds.EnsureClean();
        var active = await ReadTargetAsync(ActiveAlias, ct);
        var previous = await ReadTargetAsync(PreviousAlias, ct);
        if (previous != null && (active == null || active.Id == previous.Id))
            throw new InvalidOperationException("The index alias topology is invalid.");
        return (active, previous);
    }

    // An existing active alias is required. Bootstrap needs a separate durable
    // exclusion protocol because add alone has no compare-and-set semantics.
    // This operation also supports reversal by choosing expectedPrevious as target.
    internal async Task SwitchAsync(ProductIndexGeneration expectedActive,
        ProductIndexGeneration expectedPrevious, ProductIndexGeneration target, CancellationToken ct)
    {
        builds.EnsureClean();
        ValidateGeneration(expectedActive);
        ValidateGeneration(target);
        if (expectedPrevious != null)
            ValidateGeneration(expectedPrevious);
        if (expectedActive.Id == target.Id || expectedActive.Id == expectedPrevious?.Id)
            throw new InvalidOperationException("The requested index transition is invalid.");

        var before = await ReadAsync(ct);
        if (before.Active?.Id != expectedActive.Id || before.Previous?.Id != expectedPrevious?.Id)
            throw new InvalidOperationException("The index alias topology changed.");

        // A single request; exact names only. A missing expected removal must
        // fail the entire action list, not leave a multi-target read alias.
        var actions = expectedPrevious == null
            ? new object[] { Remove(expectedActive, ActiveAlias), Add(target, ActiveAlias), Add(expectedActive, PreviousAlias) }
            : new object[] { Remove(expectedActive, ActiveAlias), Remove(expectedPrevious, PreviousAlias),
                Add(target, ActiveAlias), Add(expectedActive, PreviousAlias) };

        var body = JsonSerializer.Serialize(new { actions });
        var response = await SendAsync(Elastic.Transport.HttpMethod.POST,
            "/_aliases?master_timeout=10s&timeout=10s", body, ct);
        if (response.ApiCallDetails?.HasSuccessfulStatusCode != true ||
            !IsAcknowledged(response.Body))
            throw new InvalidOperationException("The index alias transition is unconfirmed.");

        // A lost response or failed post-check is ambiguous. Do not retry or
        // automatically reverse: the durable lifecycle must inspect and recover.
        var after = await ReadAsync(ct);
        if (after.Active?.Id != target.Id || after.Previous?.Id != expectedActive.Id)
            throw new InvalidOperationException("The index alias transition is unconfirmed.");
    }

    private async Task<ProductIndexGeneration> ReadTargetAsync(string alias, CancellationToken ct)
    {
        var response = await SendAsync(Elastic.Transport.HttpMethod.GET, $"/_alias/{alias}", null, ct);
        if (response.ApiCallDetails.HttpStatusCode == 404 && IsMissing(response.Body, alias))
            return null;
        if (response.ApiCallDetails.HasSuccessfulStatusCode != true)
            throw new InvalidOperationException("The index alias could not be verified.");
        return ParseTarget(response.Body, IndexNamespace, alias);
    }

    private async Task<StringResponse> SendAsync(Elastic.Transport.HttpMethod method, string path,
        string body, CancellationToken ct)
    {
        builds.EnsureClean();
        ct.ThrowIfCancellationRequested();
        var client = connection.ProvisioningClient ??
            throw new InvalidOperationException("The index provisioning connection is not configured.");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(RequestBudget);
        var response = await client.Transport.RequestAsync<StringResponse>(
            new EndpointPath(method, path), body == null ? null : PostData.String(body), null,
            new RequestConfiguration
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
        if (response.ApiCallDetails?.HasExpectedContentType != true || string.IsNullOrEmpty(response.Body))
            throw new InvalidOperationException("The index alias response could not be verified.");
        return response;
    }

    private void ValidateGeneration(ProductIndexGeneration generation)
    {
        ArgumentNullException.ThrowIfNull(generation);
        ProductIndexGeneration.ValidateNamespace(IndexNamespace);
        if (!string.Equals(generation.IndexNamespace, IndexNamespace, StringComparison.Ordinal))
            throw new InvalidOperationException("The index generation is outside the configured namespace.");
    }

    private static object Remove(ProductIndexGeneration generation, string alias) =>
        new { remove = new { index = generation.Name, alias, must_exist = true } };

    private static object Add(ProductIndexGeneration generation, string alias) =>
        new { add = new { index = generation.Name, alias, is_write_index = false } };

    internal static ProductIndexGeneration ParseTarget(string body, string indexNamespace, string alias)
    {
        ProductIndexGeneration.ValidateNamespace(indexNamespace);
        if (alias != $"bonak-products-{indexNamespace}-active" &&
            alias != $"bonak-products-{indexNamespace}-previous")
            throw new ArgumentException("Invalid product index alias.", nameof(alias));

        try
        {
            using var json = JsonDocument.Parse(body);
            var indexes = json.RootElement.EnumerateObject().ToArray();
            if (indexes.Length != 1)
                throw new InvalidOperationException("An index alias must target exactly one generation.");

            string prefix = $"bonak-products-{indexNamespace}-v{ProductIndexSchema.Version}-";
            string name = indexes[0].Name;
            if (!name.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(name[prefix.Length..], "N", out var id) || id == Guid.Empty)
                throw new InvalidOperationException("The index alias targets an incompatible generation.");
            var generation = ProductIndexGeneration.FromId(indexNamespace, id);
            if (name != generation.Name)
                throw new InvalidOperationException("The index alias target name is invalid.");

            var aliases = indexes[0].Value.GetProperty("aliases").EnumerateObject().ToArray();
            if (aliases.Length != 1 || aliases[0].Name != alias)
                throw new InvalidOperationException("The index alias metadata is invalid.");
            var metadata = aliases[0].Value.EnumerateObject().ToArray();
            // Read aliases must not enable writes, add filters, custom routing
            // or hidden semantics. Reject unexpected fields rather than adopt them.
            if (metadata.Count(x => x.Name == "is_write_index" && x.Value.ValueKind == JsonValueKind.False) != 1 ||
                metadata.Any(x => x.Name != "is_write_index" &&
                    (x.Name != "is_hidden" || x.Value.ValueKind != JsonValueKind.False)) ||
                metadata.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != metadata.Length)
                throw new InvalidOperationException("The index alias is not a plain read alias.");
            return generation;
        }
        catch (Exception ex) when (ex is JsonException or System.Collections.Generic.KeyNotFoundException or
            InvalidOperationException or ArgumentException)
        {
            throw new InvalidOperationException("The index alias metadata could not be verified.");
        }
    }

    private static bool IsMissing(string body, string alias)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            return root.TryGetProperty("status", out var status) && status.TryGetInt32(out int code) && code == 404 &&
                root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String &&
                error.GetString() == $"alias [{alias}] missing";
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    internal static bool IsAcknowledged(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            return root.TryGetProperty("acknowledged", out var acknowledged) && acknowledged.ValueKind == JsonValueKind.True &&
                (!root.TryGetProperty("errors", out var errors) || errors.ValueKind == JsonValueKind.False);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return false;
        }
    }
}
