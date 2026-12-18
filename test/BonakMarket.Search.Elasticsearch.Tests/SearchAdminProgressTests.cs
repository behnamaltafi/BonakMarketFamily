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
    public void CompletedSweepStaysAt100UntilNextCheckpoint()
    {
        var model = NewSweepModel();
        model.CurrentCohortSweepCompleted = true;
        model.NextReconciliationUtc = model.ObservedUtc.AddHours(1);
        Assert.That(model.ReconciliationProgressPercent, Is.EqualTo(100));
        Assert.That(model.ReconciliationStatus, Is.EqualTo("SweepComplete"));
        model.Cursor = 20;
        model.ReconciliationHighWater = 100;
        Assert.That(model.ReconciliationProgressPercent, Is.EqualTo(20));
        Assert.That(model.ReconciliationStatus, Is.EqualTo("SweepInProgress"));
    }

    [Test]
    public void PauseAndRetryTakePrecedenceOverProgress()
    {
        var model = NewSweepModel();
        model.Cursor = 20;
        model.Paused = true;
        Assert.That(model.ReconciliationStatus, Is.EqualTo("Paused"));
        Assert.That(model.WorkerStatus, Is.EqualTo("Paused"));
        model.Paused = false;
        model.NextRetryUtc = model.ObservedUtc.AddMinutes(1);
        Assert.That(model.ReconciliationStatus, Is.EqualTo("RetryWaiting"));
        Assert.That(model.WorkerStatus, Is.EqualTo("RetryWaiting"));
    }

    [Test]
    public void RetainedRetryDoesNotInheritCandidatePause()
    {
        var model = NewSweepModel();
        model.Paused = true;
        model.ActiveGenerationId = Guid.NewGuid();
        model.RetainedCursor = 20;
        model.RetainedNextRetryUtc = model.ObservedUtc.AddMinutes(1);
        Assert.That(model.ReconciliationStatus, Is.EqualTo("RetryWaiting"));
        Assert.That(model.WorkerStatus, Is.EqualTo("RetryWaiting"));
    }

    [Test]
    public void PublicationIntentBlocksWorkStatus()
    {
        var model = NewSweepModel();
        model.PublicationPending = true;
        Assert.That(model.WorkerStatus, Is.EqualTo("PublicationPending"));
        Assert.That(model.ReconciliationStatus, Is.EqualTo("PublicationPending"));
    }

    private static SearchAdminDashboardModel NewSweepModel() => new()
    {
        State = SearchIndexBuildState.ScanComplete,
        TaskEnabled = true,
        Settings = new SearchAdminSettingsModel { IncrementalProcessingEnabled = true, ReconciliationEnabled = true },
        ObservedUtc = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc)
    };

    [Test]
    public void RetainedSweepIsIndependentOfCandidateScan()
    {
        var model = new SearchAdminDashboardModel { State = SearchIndexBuildState.Scanning,
            Cursor = 80, RetainedCursor = 20, ActiveGenerationId = Guid.NewGuid(), ReconciliationHighWater = 100 };
        Assert.That(model.ReconciliationProgressPercent, Is.EqualTo(20));
        Assert.That(model.IsRetainedSweep, Is.True);
    }
}
