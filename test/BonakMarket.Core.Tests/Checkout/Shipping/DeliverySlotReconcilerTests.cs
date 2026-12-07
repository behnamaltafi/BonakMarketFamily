using System;
using System.Linq;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Core.Tests.Shipping;

[TestFixture]
public class DeliverySlotReconcilerTests
{
    private static readonly DateTime Day = new(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);

    private static DeliverySlot Slot(int id, int start, int end, int capacity, int allocated = 0) => new()
    {
        Id = id,
        DeliveryScheduleId = 1,
        StartUtc = Day.AddHours(start),
        EndUtc = Day.AddHours(end),
        Capacity = capacity,
        AllocatedCount = allocated,
        IsActive = true
    };

    [Test]
    public void Reuses_existing_window_and_preserves_allocations()
    {
        var existing = Slot(7, 8, 12, 10, 4);
        var result = DeliverySlotReconciler.Apply(new[] { existing }, new[] { Slot(0, 8, 12, 6) });
        Assert.That(result.Single(), Is.SameAs(existing));
        Assert.That(existing.Capacity, Is.EqualTo(6));
        Assert.That(existing.AllocatedCount, Is.EqualTo(4));
    }

    [Test]
    public void Lower_capacity_below_allocations_disables_window_without_rewriting_history()
    {
        var existing = Slot(7, 8, 12, 10, 4);
        var result = DeliverySlotReconciler.Apply(new[] { existing }, new[] { Slot(0, 8, 12, 3) });
        Assert.That(result, Is.Empty);
        Assert.That(existing.IsActive, Is.False);
        Assert.That(existing.Capacity, Is.EqualTo(10));
        Assert.That(existing.AllocatedCount, Is.EqualTo(4));
    }

    [Test]
    public void Obsolete_allocated_window_blocks_overlapping_replacements()
    {
        var old = Slot(7, 8, 12, 10, 1);
        var result = DeliverySlotReconciler.Apply(new[] { old },
            new[] { Slot(0, 8, 10, 5), Slot(0, 10, 12, 5), Slot(0, 12, 14, 5) });
        Assert.That(old.IsActive, Is.False);
        Assert.That(result.Single().StartUtc, Is.EqualTo(Day.AddHours(12)));
    }

    [Test]
    public void Closed_day_disables_existing_slots_without_deleting_allocations()
    {
        var old = Slot(7, 8, 12, 10, 1);
        Assert.That(DeliverySlotReconciler.Apply(new[] { old }, Array.Empty<DeliverySlot>()), Is.Empty);
        Assert.That(old.IsActive, Is.False);
        Assert.That(old.AllocatedCount, Is.EqualTo(1));
    }

    [Test]
    public void Released_obsolete_window_allows_new_capacity()
    {
        var old = Slot(7, 8, 12, 10);
        var result = DeliverySlotReconciler.Apply(new[] { old }, new[] { Slot(0, 9, 11, 5) });
        Assert.That(old.IsActive, Is.False);
        Assert.That(result.Single().Capacity, Is.EqualTo(5));
    }
}
