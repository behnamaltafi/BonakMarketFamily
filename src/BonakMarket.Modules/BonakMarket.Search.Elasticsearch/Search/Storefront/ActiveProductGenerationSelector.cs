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

    public async Task<ActiveGenerationEvidence> TrySelectAsync(int languageId, CancellationToken ct)
    {
        if (languageId <= 0)
            return null;
        return await InspectAsync(languageId, ct);
    }

    // Explicit admin diagnostic may inspect index evidence with customer routing
    // disabled. It does not write settings or certify production readiness.
    internal async Task<ActiveGenerationEvidence> InspectAsync(int? languageId, CancellationToken ct)
    {
        var evidence = await readiness.ReadAsync(languageId, ct);
        if (evidence == null)
            return null;

        var generation = evidence.Generation;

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

            return evidence;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The active alias check exceeded its budget.");
        }
    }

    public async Task<bool> IsCurrentAsync(ActiveGenerationEvidence evidence, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (!await policy.IsEnabledAsync(ct))
            return false;

        // Recheck the exact requested language and the committed version fence.
        // Do not accept a response read before a new batch or an ABA role change.
        var current = await readiness.ReadAsync(evidence.LanguageId, ct);
        return current != null &&
            current.Generation.Id == evidence.Generation.Id &&
            string.Equals(current.Generation.IndexNamespace, evidence.Generation.IndexNamespace, StringComparison.Ordinal) &&
            current.PublicationEpoch == evidence.PublicationEpoch &&
            current.AcknowledgedBatchVersion == evidence.AcknowledgedBatchVersion &&
            current.CoverageEpoch == evidence.CoverageEpoch &&
            current.CapturedThroughVersion == evidence.CapturedThroughVersion;
    }
}
