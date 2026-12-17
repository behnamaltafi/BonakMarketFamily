using System;
using System.Collections.Generic;
using System.Text.Json;
using BonakMarket.Core.Search;
using BonakMarket.Search.Elasticsearch.Documents;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Search;
using BonakMarket.Search.Elasticsearch.Search.Storefront;
using BonakMarket.Search.Elasticsearch.Search.Synonyms;
using NUnit.Framework;

namespace BonakMarket.Search.Elasticsearch.Tests;

[TestFixture]
public sealed class SearchProviderContractTests
{
    [Test]
    public void LiteralQueryRejectsAdvancedSyntaxAndPreservesNativeMode()
    {
        var request = new ProductCandidateRequest("milk", 1, SearchMode.Contains, true, false, false, false, 1);
        Assert.That(ProductCandidateQuery.TryCreate(request), Is.Not.Null);
        Assert.That(ProductCandidateQuery.TryCreate(request with { Term = "*:*" }), Is.Null);
        Assert.That(ProductCandidateQuery.TryCreate(request with { Term = new string('a', 201) }), Is.Null);
    }

    [Test]
    public void NumericQueryDoesNotUseFuzzyMatching()
    {
        var query = ProductCandidateQuery.TryCreate(new ProductCandidateRequest("milk 12", 1, SearchMode.Contains,
            true, false, false, false, 1));
        Assert.That(query, Is.Not.Null);
        Assert.That(query, Does.Not.Contain("fuzziness"));
    }

    [Test]
    public void SynonymsAreScopedAndDirectional()
    {
        var doc = new SynonymPolicy.Document(1, 2, 1, true,
            new[] { new SynonymRule("milk", new[] { "dairy" }) });
        Assert.That(SynonymPolicy.TryValidate(doc, 1, 2, out var snapshot), Is.True);
        Assert.That(snapshot.Expand("milk"), Is.EqualTo(new[] { "dairy" }));
        Assert.That(snapshot.Expand("dairy"), Is.Empty);
        Assert.That(SynonymPolicy.TryValidate(doc, 2, 2, out _), Is.False);
    }

    [TestCase(false, 0, "eq", 1, 1, "index", ProductCandidateStatus.Complete)]
    [TestCase(true, 0, "eq", 1, 1, "index", ProductCandidateStatus.Unavailable)]
    [TestCase(false, 1, "eq", 1, 1, "index", ProductCandidateStatus.Unavailable)]
    [TestCase(false, 0, "gte", 1001, 1, "index", ProductCandidateStatus.Overflow)]
    [TestCase(false, 0, "eq", 1, 2, "index", ProductCandidateStatus.Unavailable)]
    [TestCase(false, 0, "eq", 1, 1, "wrong", ProductCandidateStatus.Unavailable)]
    public void CandidateParserRejectsIncompleteOrMismatchedResults(bool timeout, int failed, string relation,
        int count, int language, string index, ProductCandidateStatus expected)
    {
        var body = JsonSerializer.Serialize(new
        {
            timed_out = timeout,
            _shards = new { total = 1, successful = 1 - failed, failed },
            hits = new
            {
                total = new { value = count, relation },
                hits = new[] { new { _id = "7:1", _index = index, _score = 90,
                    fields = new { productId = new[] { 7 }, languageId = new[] { language } } } }
            }
        });
        var result = ProductCandidateReader.ParseResponse("index", 1, body);
        Assert.That(result.Status, Is.EqualTo(expected));
        Assert.That(result.Hits.Count, Is.EqualTo(expected == ProductCandidateStatus.Complete ? 1 : 0));
    }

    [Test]
    public void PlainReadAliasMustMatchExactConcreteGeneration()
    {
        var generation = ProductIndexGeneration.New("test-search");
        string alias = "bonak-products-test-search-active";
        string body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [generation.Name] = new { aliases = new Dictionary<string, object>
                { [alias] = new { is_write_index = false } } }
        });
        Assert.That(ProductIndexAliasTransport.ParseTarget(body, generation.IndexNamespace, alias).Id,
            Is.EqualTo(generation.Id));

        string writable = body.Replace("false", "true", StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() =>
            ProductIndexAliasTransport.ParseTarget(writable, generation.IndexNamespace, alias));
    }

    [Test]
    public void BulkAcknowledgementRequiresExactVersion()
    {
        var document = ProductIndexDocument.Tombstone(7, 1, 21);
        string body = JsonSerializer.Serialize(new
        {
            errors = false,
            items = new[] { new { index = new { _id = "7:1", _index = "index", status = 200, _version = 21 } } }
        });
        Assert.That(ProductIndexBulkWriter.ParseResponse("index", new[] { document }, body).IsComplete(1), Is.True);
        Assert.Throws<InvalidOperationException>(() => ProductIndexBulkWriter.ParseResponse("index",
            new[] { document }, body.Replace("21", "20", StringComparison.Ordinal)));
    }

    [Test]
    public void CircuitRejectsSeventeenthConcurrentRequestAndOpensAfterThreeFailures()
    {
        var circuit = new SearchCircuitBreaker();
        var admissions = new List<SearchCircuitBreaker.Admission>();
        try
        {
            for (int i = 0; i < 16; i++)
            {
                var admission = circuit.TryEnter();
                Assert.That(admission, Is.Not.Null);
                admissions.Add(admission);
            }
            Assert.That(circuit.TryEnter(), Is.Null);
        }
        finally
        {
            foreach (var admission in admissions)
                admission.Dispose();
        }

        for (int i = 0; i < 3; i++)
        {
            using var admission = circuit.TryEnter();
            Assert.That(admission, Is.Not.Null);
            admission.Complete(SearchCircuitOutcome.Failure);
        }

        Assert.That(circuit.TryEnter(), Is.Null);
    }
}
