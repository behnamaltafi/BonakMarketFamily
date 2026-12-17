using System;
using BonakMarket.Search.Elasticsearch.Domain;
using BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;
using NUnit.Framework;

namespace BonakMarket.Search.Elasticsearch.Tests;

[TestFixture]
public sealed class ProjectionFenceTests
{
    [Test]
    public void EstablishmentRequiresNewSweepOnlyOnce()
    {
        var checkpoint = new SearchCaptureCheckpoint
        {
            BootstrapComplete = true,
            CapturedThroughVersion = 10,
            RequiredSweepAfterVersion = 40
        };
        CaptureProjectionFence.Establish(checkpoint, 50);

        Assert.Multiple(() =>
        {
            Assert.That(checkpoint.ProjectionFenceEstablished, Is.True);
            Assert.That(CaptureCoverageGate.CoversSweep(checkpoint, 50), Is.False);
            Assert.That(CaptureCoverageGate.CoversSweep(checkpoint, 51), Is.True);
        });

        CaptureProjectionFence.Establish(checkpoint, 90);
        Assert.That(checkpoint.RequiredSweepAfterVersion, Is.EqualTo(50));

        checkpoint.ProjectionFenceEstablished = false;
        CaptureProjectionFence.Establish(checkpoint, 100);
        Assert.That(checkpoint.RequiredSweepAfterVersion, Is.EqualTo(100));
    }

    [Test]
    public void CannotEstablishDuringBootstrapOrOpenWindowOrFault()
    {
        var checkpoint = new SearchCaptureCheckpoint { CapturedThroughVersion = 10 };
        Assert.Throws<InvalidOperationException>(() => CaptureProjectionFence.Establish(checkpoint, 50));

        checkpoint.BootstrapComplete = true;
        checkpoint.FailureCode = "source_boundary_invalid";
        Assert.Throws<InvalidOperationException>(() => CaptureProjectionFence.Establish(checkpoint, 50));
        checkpoint.FailureCode = null;
        CaptureWindow.Open(checkpoint, 20);
        Assert.Throws<InvalidOperationException>(() => CaptureProjectionFence.Establish(checkpoint, 50));
    }

    [Test]
    public void LaggedWindowDisablesMaskUntilFullyCaughtUp()
    {
        var checkpoint = new SearchCaptureCheckpoint
        {
            BootstrapComplete = true,
            CapturedThroughVersion = 10,
            ProductColumnMaskSafe = true
        };
        CaptureWindow.Open(checkpoint, 20);
        for (int kind = 0; kind <= (int)CaptureSourceKind.Store; kind++)
            CaptureWindow.FinishSource(checkpoint);

        CaptureProductMaskPolicy.RecordCompletedWindow(checkpoint, 25);
        Assert.That(checkpoint.ProductColumnMaskSafe, Is.False);

        CaptureWindow.Open(checkpoint, 25);
        for (int kind = 0; kind <= (int)CaptureSourceKind.Store; kind++)
            CaptureWindow.FinishSource(checkpoint);

        CaptureProductMaskPolicy.RecordCompletedWindow(checkpoint, 25);
        Assert.That(checkpoint.ProductColumnMaskSafe, Is.True);
    }
}
