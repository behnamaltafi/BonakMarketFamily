using System;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;
using NUnit.Framework;

namespace BonakMarket.Search.Elasticsearch.Tests;

[TestFixture]
public sealed class CaptureWindowTests
{
    private static SearchCaptureCheckpoint Initialized(long version = 10) => new()
    {
        BootstrapComplete = true,
        CapturedThroughVersion = version
    };

    [Test]
    public void AdditiveUpgradeIsClosed()
    {
        var checkpoint = Initialized();
        Assert.That(CaptureWindow.IsClosed(checkpoint), Is.True);
        Assert.That(CaptureWindow.IsValid(checkpoint, 10), Is.True);
    }

    [Test]
    public void OpenWindowKeepsCommittedVersion()
    {
        var checkpoint = Initialized();
        CaptureWindow.Open(checkpoint, 20);

        Assert.Multiple(() =>
        {
            Assert.That(checkpoint.CapturedThroughVersion, Is.EqualTo(10));
            Assert.That(checkpoint.WindowThroughVersion, Is.EqualTo(20));
            Assert.That(checkpoint.WindowCursorVersion, Is.EqualTo(10));
            Assert.That(checkpoint.WindowCursorRowId, Is.Zero);
            Assert.That(CaptureWindow.IsClosed(checkpoint), Is.False);
            Assert.That(CaptureWindow.IsValid(checkpoint, 30), Is.True);
        });
    }

    [Test]
    public void SameVersionRowsCanResumeAcrossPageBoundaries()
    {
        var checkpoint = Initialized();
        CaptureWindow.Open(checkpoint, 20);
        CaptureWindow.Advance(checkpoint, new CaptureSourceChange(500, 15, "I"));

        // Persisted cursor is the only progress evidence after a restart.
        var resumed = Initialized(checkpoint.CapturedThroughVersion);
        resumed.WindowThroughVersion = checkpoint.WindowThroughVersion;
        resumed.WindowSourceKind = checkpoint.WindowSourceKind;
        resumed.WindowCursorVersion = checkpoint.WindowCursorVersion;
        resumed.WindowCursorRowId = checkpoint.WindowCursorRowId;

        CaptureWindow.Advance(resumed, new CaptureSourceChange(1000, 15, "I"));
        CaptureWindow.Advance(resumed, new CaptureSourceChange(2, 16, "U"));

        Assert.Multiple(() =>
        {
            Assert.That(resumed.WindowCursorVersion, Is.EqualTo(16));
            Assert.That(resumed.WindowCursorRowId, Is.EqualTo(2));
            Assert.That(resumed.CapturedThroughVersion, Is.EqualTo(10));
            Assert.That(CaptureWindow.IsValid(resumed, 22), Is.True);
        });
    }

    [Test]
    public void FinishRequiresEverySourceBeforeCommittingUpperVersion()
    {
        var checkpoint = Initialized();
        CaptureWindow.Open(checkpoint, 20);

        for (int kind = 0; kind < (int)CaptureSourceKind.Store; kind++)
        {
            CaptureWindow.Advance(checkpoint, new CaptureSourceChange(1, 15, "U"));
            Assert.That(CaptureWindow.FinishSource(checkpoint), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(checkpoint.CapturedThroughVersion, Is.EqualTo(10));
                Assert.That(checkpoint.WindowSourceKind, Is.EqualTo(kind + 1));
                Assert.That(checkpoint.WindowCursorVersion, Is.EqualTo(10));
                Assert.That(checkpoint.WindowCursorRowId, Is.Zero);
                Assert.That(CaptureWindow.IsClosed(checkpoint), Is.False);
            });
        }

        Assert.That(CaptureWindow.FinishSource(checkpoint), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(checkpoint.CapturedThroughVersion, Is.EqualTo(20));
            Assert.That(CaptureWindow.IsClosed(checkpoint), Is.True);
            Assert.That(CaptureWindow.IsValid(checkpoint, 25), Is.True);
        });

        CaptureWindow.Open(checkpoint, 25);
        Assert.That(checkpoint.WindowCursorVersion, Is.EqualTo(20));
    }

    [TestCase(15, 500)]
    [TestCase(15, 499)]
    [TestCase(14, 1000)]
    [TestCase(21, 1)]
    [TestCase(16, 0)]
    public void RejectsDuplicateRegressedOrOutOfWindowCursor(long version, int id)
    {
        var checkpoint = Initialized();
        CaptureWindow.Open(checkpoint, 20);
        CaptureWindow.Advance(checkpoint, new CaptureSourceChange(500, 15, "U"));

        Assert.Throws<InvalidOperationException>(() =>
            CaptureWindow.Advance(checkpoint, new CaptureSourceChange(id, version, "U")));
        Assert.That(checkpoint.WindowCursorVersion, Is.EqualTo(15));
        Assert.That(checkpoint.WindowCursorRowId, Is.EqualTo(500));
    }

    [TestCase(-1, 10, 0)]
    [TestCase(5, 10, 0)]
    [TestCase(0, 9, 0)]
    [TestCase(0, 21, 1)]
    [TestCase(0, 10, 1)]
    [TestCase(0, 15, 0)]
    public void InvalidPersistedCursorNeverQualifies(int kind, long cursorVersion, int cursorId)
    {
        var checkpoint = Initialized();
        CaptureWindow.Open(checkpoint, 20);
        checkpoint.WindowSourceKind = kind;
        checkpoint.WindowCursorVersion = cursorVersion;
        checkpoint.WindowCursorRowId = cursorId;

        Assert.That(CaptureWindow.IsValid(checkpoint, 25), Is.False);
        Assert.Throws<InvalidOperationException>(() => CaptureWindow.FinishSource(checkpoint));
    }

    [Test]
    public void RejectsClosedStateWithResidualCursorAndRegressedSource()
    {
        var checkpoint = Initialized();
        Assert.That(CaptureWindow.IsValid(checkpoint, 9), Is.False);
        checkpoint.WindowCursorRowId = 1;

        Assert.That(CaptureWindow.IsClosed(checkpoint), Is.False);
        Assert.That(CaptureWindow.IsValid(checkpoint, 20), Is.False);
        Assert.Throws<InvalidOperationException>(() => CaptureWindow.Open(checkpoint, 20));
    }

    [Test]
    public void CannotOpenBeforeInitializationOrReopenAnActiveWindow()
    {
        var checkpoint = new SearchCaptureCheckpoint { CapturedThroughVersion = 10 };
        Assert.Throws<InvalidOperationException>(() => CaptureWindow.Open(checkpoint, 20));

        checkpoint.BootstrapComplete = true;
        Assert.Throws<InvalidOperationException>(() => CaptureWindow.Open(checkpoint, 10));
        CaptureWindow.Open(checkpoint, 20);
        Assert.Throws<InvalidOperationException>(() => CaptureWindow.Open(checkpoint, 30));
        Assert.That(CaptureWindow.IsValid(checkpoint, 19), Is.False);
    }

    [Test]
    public void ClosedWindowCannotAdvanceOrFinish()
    {
        var checkpoint = Initialized();
        Assert.Throws<InvalidOperationException>(() =>
            CaptureWindow.Advance(checkpoint, new CaptureSourceChange(1, 11, "U")));
        Assert.Throws<InvalidOperationException>(() => CaptureWindow.FinishSource(checkpoint));
        Assert.That(checkpoint.CapturedThroughVersion, Is.EqualTo(10));
    }
}
