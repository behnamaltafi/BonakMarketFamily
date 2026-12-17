using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Configuration;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Services;

namespace BonakMarket.Search.Elasticsearch.Diagnostics;

// Optional subsystem probe, not the host's liveness/readiness gate.
internal sealed class ElasticsearchConnectivityProbe(
    ISettingFactory settings,
    ElasticsearchConnection connection)
{
    internal async Task<ConnectivityState> CheckAsync(CancellationToken ct, bool explicitDiagnostic = false)
    {
        ct.ThrowIfCancellationRequested();
        var policy = await settings.LoadSettingsAsync<ElasticsearchSearchSettings>(0);
        if (!policy.Enabled && !explicitDiagnostic)
            return ConnectivityState.Disabled;

        ct.ThrowIfCancellationRequested();
        var client = connection.Client;
        if (client == null)
            return ConnectivityState.NotConfigured;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromMilliseconds(1000));
        try
        {
            var response = await client.PingAsync(cancellationToken: budget.Token);
            ct.ThrowIfCancellationRequested();
            return response.IsValidResponse && !budget.IsCancellationRequested
                ? ConnectivityState.Reachable
                : ConnectivityState.Unavailable;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return ConnectivityState.Unavailable;
        }
        catch (HttpRequestException)
        {
            ct.ThrowIfCancellationRequested();
            return ConnectivityState.Unavailable;
        }
    }
}
