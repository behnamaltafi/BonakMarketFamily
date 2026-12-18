using System;
using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using Microsoft.Extensions.Configuration;

namespace BonakMarket.Search.Elasticsearch.Services;

// Only trusted deployment configuration can supply the endpoint and credentials.
// Construct the shared client lazily; installation and application startup require no network I/O.
internal sealed class ElasticsearchConnection
{
    private readonly Lazy<ElasticsearchClient> _client;
    private readonly Lazy<ElasticsearchClient> _provisioningClient;
    private readonly Lazy<ElasticsearchClient> _indexingClient;

    public ElasticsearchConnection(IConfiguration configuration)
    {
        _client = new Lazy<ElasticsearchClient>(() => CreateClient(configuration, "ApiKey"));
        _provisioningClient = new Lazy<ElasticsearchClient>(() => CreateClient(configuration, "ProvisioningApiKey"));
        _indexingClient = new Lazy<ElasticsearchClient>(() => CreateClient(configuration, "IndexingApiKey"));
    }

    internal ElasticsearchClient Client => _client.Value;

    internal ElasticsearchClient ProvisioningClient => _provisioningClient.Value;
    internal ElasticsearchClient IndexingClient => _indexingClient.Value;

    private static ElasticsearchClient CreateClient(IConfiguration configuration, string keyName)
    {
        var section = configuration.GetSection("BonakMarket:Search:Elasticsearch");
        var apiKey = section[keyName];
        if (!TryParseEndpoint(section["Endpoint"], out var endpoint) || string.IsNullOrWhiteSpace(apiKey))
            return null;

        var settings = new ElasticsearchClientSettings(endpoint)
            .Authentication(new ApiKey(apiKey))
            .RequestTimeout(keyName == "ApiKey" ? TimeSpan.FromMilliseconds(750) : TimeSpan.FromSeconds(45))
            .PingTimeout(TimeSpan.FromMilliseconds(500))
            .MaximumRetries(0);

        var fingerprint = section["CaFingerprint"];
        if (!string.IsNullOrWhiteSpace(fingerprint))
        {
            fingerprint = fingerprint.Replace(":", string.Empty).Trim();
            if (fingerprint.Length != 64 || !IsHex(fingerprint))
                return null;

            settings.CertificateFingerprint(fingerprint);
        }

        return new ElasticsearchClient(settings);
    }

    internal static bool TryParseEndpoint(string value, out Uri endpoint)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out endpoint)
            && endpoint.Scheme == Uri.UriSchemeHttps
            && !string.IsNullOrWhiteSpace(endpoint.Host)
            && string.IsNullOrEmpty(endpoint.UserInfo)
            && string.IsNullOrEmpty(endpoint.Query)
            && string.IsNullOrEmpty(endpoint.Fragment)
            && endpoint.AbsolutePath == "/";
    }

    private static bool IsHex(string value)
    {
        foreach (var character in value)
        {
            if (!Uri.IsHexDigit(character))
                return false;
        }

        return true;
    }
}
