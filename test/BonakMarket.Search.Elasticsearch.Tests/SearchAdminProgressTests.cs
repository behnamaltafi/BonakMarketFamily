using System;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Models;
using NUnit.Framework;

namespace BonakMarket.Search.Elasticsearch.Tests;

[TestFixture]
public sealed class SearchAdminProgressTests
{
    [TestCase(0, 50, 100, 2, 25)]
    [TestCase(1, 50, 100, 2, 75)]
    [TestCase(1, 100, 100, 2, 99)]
    public void BaselineEstimateIncludesCompletedLanguagePasses(int offset, int cursor, int highWater, int languages, int expected)
    {
        var model = new SearchAdminDashboardModel { State = SearchIndexBuildState.Scanning,
            LanguageOffset = offset, Cursor = cursor, HighWater = highWater, LanguageCount = languages };
        Assert.That(model.BaselineProgressPercent, Is.EqualTo(expected));
    }

    [Test]
    public void CompletedBaselineIsNotResetByReconciliationCursor()
    {
        var model = new SearchAdminDashboardModel { State = SearchIndexBuildState.ScanComplete, Cursor = 15 };
        Assert.That(model.BaselineProgressPercent, Is.EqualTo(100));
    }

    [TestCase(50, 100, 50)]
    [TestCase(150, 100, 99)]
    [TestCase(0, 100, null)]
    [TestCase(100, 0, null)]
    public void SweepEstimateDoesNotClaimCompletion(int cursor, int highWater, int? expected)
    {
        var model = new SearchAdminDashboardModel { State = SearchIndexBuildState.ScanComplete,
            Cursor = cursor, ReconciliationHighWater = highWater };
        Assert.That(model.ReconciliationProgressPercent, Is.EqualTo(expected));
    }

    [Test]
    public void RetainedSweepIsIndependentOfCandidateScan()
    {
        var model = new SearchAdminDashboardModel { State = SearchIndexBuildState.Scanning,
            Cursor = 80, RetainedCursor = 20, ActiveGenerationId = Guid.NewGuid(), ReconciliationHighWater = 100 };
        Assert.That(model.ReconciliationProgressPercent, Is.EqualTo(20));
        Assert.That(model.IsRetainedSweep, Is.True);
    }
}
