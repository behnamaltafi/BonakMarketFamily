using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using BonakMarket.Search.Elasticsearch.Configuration;
using NUnit.Framework;

namespace BonakMarket.Search.Elasticsearch.Tests;

[TestFixture]
public sealed class ReleaseGateTests
{
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("invalid", false)]
    [TestCase("false", false)]
    [TestCase("true", true)]
    public void RequiresExplicitDeploymentApproval(string value, bool allowed)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string> { ["BonakMarket:Search:Elasticsearch:CustomerRoutingAllowed"] = value })
            .Build();

        Assert.That(CustomerRoutingReleaseGate.IsAllowed(configuration), Is.EqualTo(allowed));
    }
}
