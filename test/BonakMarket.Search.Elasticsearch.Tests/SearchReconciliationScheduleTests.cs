using System;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Domain;
using NUnit.Framework;

namespace BonakMarket.Search.Elasticsearch.Tests;

[TestFixture]
public sealed class SearchReconciliationScheduleTests
{
    private static readonly DateTime Now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

    [TestCase(1, 3, true)]
    [TestCase(24, 72, true)]
    [TestCase(0, 3, false)]
    [TestCase(24, 24, false)]
    [TestCase(169, 720, false)]
    [TestCase(24, 721, false)]
    public void SettingsValidateIntervalAndEvidenceIndependently(int interval, int age, bool expected) =>
        Assert.That(SearchReconciliationSchedule.IsValid(interval, age), Is.EqualTo(expected));

    [Test]
    public void CompletedSweepDoesNotRestartUntilItsIntervalHasElapsed()
    {
        var completed = Row(11, 15, Now.AddHours(-2));
        Assert.That(SearchReconciliationSchedule.Evaluate(Now, 24, 72, 10, 1, new[] { completed }).NextDueUtc,
            Is.EqualTo(Now.AddHours(22)));
    }

    [Test]
    public void ExpiredIntervalIsDue()
    {
        var completed = Row(11, 15, Now.AddHours(-25));
        Assert.That(SearchReconciliationSchedule.Evaluate(Now, 24, 72, 10, 1, new[] { completed }).NextDueUtc,
            Is.EqualTo(Now.AddHours(-1)));
    }

    [Test]
    public void FirstOrInvalidatedSweepOverridesInterval()
    {
        var completed = Row(11, 15, Now.AddMinutes(-5));
        Assert.That(SearchReconciliationSchedule.Evaluate(Now, 24, 72, 11, 1, new[] { completed }).NextDueUtc, Is.EqualTo(Now));
        Assert.That(SearchReconciliationSchedule.Evaluate(Now, 24, 72, 0, 1, Array.Empty<SearchIndexGeneration>()).NextDueUtc, Is.EqualTo(Now));
        Assert.That(SearchReconciliationSchedule.Evaluate(Now, 24, 72, 0, 2, new[] { completed }).NextDueUtc, Is.EqualTo(Now));
    }

    [Test]
    public void DifferingCohortVersionsCannotDeferCommonSweep()
    {
        var rows = new[] { Row(11, 15, Now.AddMinutes(-5)), Row(12, 16, Now.AddMinutes(-4)) };
        Assert.That(SearchReconciliationSchedule.Evaluate(Now, 24, 72, 0, 2, rows).NextDueUtc, Is.EqualTo(Now));
    }

    [Test]
    public void RenewalStartsBeforePreviousEvidenceExpires()
    {
        var row = Row(11, 15, Now);
        row.LastCompletedSweepStartedOnUtc = Now.AddHours(-10);
        var status = SearchReconciliationSchedule.Evaluate(Now, 24, 36, 0, 1, new[] { row });
        Assert.That(status.NextDueUtc, Is.EqualTo(Now.AddHours(16).AddMinutes(-1)));
        Assert.That(status.EvidenceExpiresUtc, Is.EqualTo(Now.AddHours(26)));
        Assert.That(status.AdvancedForRenewal, Is.True);
    }

    [Test]
    public void ImpossibleWindowDoesNotCauseContinuousSweeps()
    {
        var row = Row(11, 15, Now);
        row.LastCompletedSweepStartedOnUtc = Now.AddHours(-4);
        var status = SearchReconciliationSchedule.Evaluate(Now, 1, 3, 0, 1, new[] { row });
        Assert.That(status.NextDueUtc, Is.EqualTo(Now.AddHours(1)));
        Assert.That(status.RenewalWindowTooShort, Is.True);
        Assert.That(status.AdvancedForRenewal, Is.False);
    }

    private static SearchIndexGeneration Row(long start, long end, DateTime completion) => new()
    {
        BaselineComplete = true,
        LastCompletedSweepStartVersion = start,
        LastCompletedSweepVersion = end,
        LastAcknowledgedBatchVersion = end,
        LastCompletedSweepStartedOnUtc = completion.AddHours(-1),
        LastSweepCompletedOnUtc = completion
    };
}
