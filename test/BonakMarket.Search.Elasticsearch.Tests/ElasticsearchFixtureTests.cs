using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Transport;
using Microsoft.Extensions.Configuration;
using BonakMarket.Core.Search;
using BonakMarket.Search.Elasticsearch.Documents;
using BonakMarket.Search.Elasticsearch.Indexing.Mapping;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Search;
using BonakMarket.Search.Elasticsearch.Services;
using NUnit.Framework;

namespace BonakMarket.Search.Elasticsearch.Tests;

// Explicitly opt-in disposable cluster. Credentials must be restricted to
// bonak-products-fixture-*; no aliases or existing index names are modified.
[TestFixture]
[Category("Integration")]
public sealed class ElasticsearchFixtureTests
{
    [Test]
    public async Task RealSchemaSearchRefreshAndExternalVersionFence()
    {
        string endpoint = Environment.GetEnvironmentVariable("BONAKMARKET_SEARCH_TEST_ES_ENDPOINT");
        string key = Environment.GetEnvironmentVariable("BONAKMARKET_SEARCH_TEST_ES_API_KEY");
        string provisioningKey = Environment.GetEnvironmentVariable("BONAKMARKET_SEARCH_TEST_ES_PROVISIONING_KEY");
        string indexingKey = Environment.GetEnvironmentVariable("BONAKMARKET_SEARCH_TEST_ES_INDEXING_KEY");
        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(key) ||
            string.IsNullOrWhiteSpace(provisioningKey) || string.IsNullOrWhiteSpace(indexingKey) ||
            Environment.GetEnvironmentVariable("BONAKMARKET_SEARCH_TEST_ES_ALLOW_MUTATIONS") != "true")
            Assert.Ignore("Explicit disposable Elasticsearch fixture configuration is required.");

        string ns = "fixture-" + Guid.NewGuid().ToString("N");
        const string prefix = "BonakMarket:Search:Elasticsearch:";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            [prefix + "Endpoint"] = endpoint,
            [prefix + "ApiKey"] = key,
            [prefix + "ProvisioningApiKey"] = provisioningKey,
            [prefix + "IndexingApiKey"] = indexingKey,
            [prefix + "CaFingerprint"] = Environment.GetEnvironmentVariable("BONAKMARKET_SEARCH_TEST_ES_CA_FINGERPRINT"),
            [prefix + "IndexNamespace"] = ns
        }).Build();

        var connection = new ElasticsearchConnection(configuration);
        var generation = ProductIndexGeneration.New(ns);
        var provisioner = new ProductIndexProvisioner(connection, configuration);
        var writer = new ProductIndexBulkWriter(connection, configuration);
        // StoreId zero is a deliberately unscoped synthetic fixture, not a
        // customer request. It does not access the SQL synonym store.
        var reader = new ProductCandidateReader(connection, configuration, null);
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        bool created = false;
        try
        {
            await provisioner.CreateAsync(generation, 1, 0, budget.Token);
            created = true;
            string[] names = ProductIndexText.Names(new[] { "\u0634\u06cc\u0631 \u06a9\u0627\u06a9\u0627\u0626\u0648" });
            var doc = ProductIndexDocument.Tombstone(7, 1, 10) with
            {
                Name = names,
                NormalizedName = ProductIndexText.CompactNames(names),
                Sku = "FIX-7",
                Published = true,
                Deleted = false,
                LimitedToStores = false,
                SubjectToAcl = false
            };
            Assert.That((await writer.WriteAsync(generation, new[] { doc }, budget.Token)).IsComplete(1), Is.True);
            await writer.RefreshAsync(generation, budget.Token);
            var query = new ProductCandidateRequest("FIX-7", 1, SearchMode.Contains, true, false, false, false);
            var result = await reader.ReadAsync(generation, query, budget.Token);
            Assert.That(result.Status, Is.EqualTo(ProductCandidateStatus.Complete));
            Assert.That(result.Hits.Count, Is.EqualTo(1));
            Assert.That(result.Hits[0].ProductId, Is.EqualTo(7));
            var textResult = await reader.ReadAsync(generation, query with { Term = names[0] }, budget.Token);
            Assert.That(textResult.Status, Is.EqualTo(ProductCandidateStatus.Complete));
            Assert.That(textResult.Hits.Count, Is.EqualTo(1));

            Assert.That((await writer.WriteAsync(generation,
                new[] { ProductIndexDocument.Tombstone(7, 1, 11) }, budget.Token)).IsComplete(1), Is.True);
            var stale = await writer.WriteAsync(generation, new[] { doc }, budget.Token);
            Assert.That(stale.IsComplete(1), Is.False);
            await writer.RefreshAsync(generation, budget.Token);
            var deleted = await reader.ReadAsync(generation, query, budget.Token);
            Assert.That(deleted.Status, Is.EqualTo(ProductCandidateStatus.Complete));
            Assert.That(deleted.Hits, Is.Empty);
        }
        finally
        {
            // The exact fixture index may be deleted only after acknowledged
            // creation. A timeout during creation is an operator-review orphan.
            if (created)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var response = await connection.ProvisioningClient.Transport.RequestAsync<StringResponse>(
                    new EndpointPath(Elastic.Transport.HttpMethod.DELETE, $"/{generation.Name}"), null, null,
                    new RequestConfiguration { MaxRetries = 0, RequestTimeout = TimeSpan.FromSeconds(30) }, cleanup.Token);
                Assert.That(response.ApiCallDetails?.HasSuccessfulStatusCode, Is.True, "Fixture index cleanup failed.");
            }
        }
    }
}
