using System;
using System.Linq;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Shipping.Scheduling;

namespace BonakMarket.Core.Tests.Shipping;

[TestFixture]
public class DeliveryCalendarTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc);

    private static DeliverySchedule Schedule() => new()
    {
        Id = 1,
        IsActive = true,
        TimeZoneId = "UTC",
        MaxBookingDays = 2,
        MinimumLeadTimeMinutes = 60,
        ReservationTimeoutMinutes = 15
    };

    private static DeliveryWeeklyRule Rule(DayOfWeek day, int start, int end, int capacity = 10) => new()
    {
        DeliveryScheduleId = 1,
        DayOfWeek = day,
        StartMinute = start,
        EndMinute = end,
        Capacity = capacity,
        IsActive = true
    };

    [Test]
    public void Excludes_cutoff_and_outside_horizon()
    {
        var rules = new[]
        {
            Rule(DayOfWeek.Sunday, 510, 540),
            Rule(DayOfWeek.Sunday, 540, 600),
            Rule(DayOfWeek.Monday, 600, 660),
            Rule(DayOfWeek.Tuesday, 600, 660)
        };

        var result = DeliveryCalendar.BuildSlots(Schedule(), rules, Array.Empty<DeliveryScheduleException>(), Now);

        Assert.That(result.Select(x => x.StartUtc), Is.EqualTo(new[] { Now.AddHours(1), Now.Date.AddDays(1).AddHours(10) }));
        Assert.That(result.All(x => x.Capacity == 10 && x.AllocatedCount == 0), Is.True);
    }

    [Test]
    public void Date_closure_and_override_replace_weekly_rules()
    {
        var rules = new[] { Rule(DayOfWeek.Sunday, 600, 660), Rule(DayOfWeek.Monday, 600, 660) };
        var exceptions = new[]
        {
            new DeliveryScheduleException { DeliveryScheduleId = 1, Date = new DateOnly(2026, 12, 6), IsClosed = true },
            new DeliveryScheduleException { DeliveryScheduleId = 1, Date = new DateOnly(2026, 12, 7), StartMinute = 720, EndMinute = 780, Capacity = 3 }
        };

        var result = DeliveryCalendar.BuildSlots(Schedule(), rules, exceptions, Now);

        Assert.That(result.Count, Is.EqualTo(1));
        Assert.That(result[0].StartUtc, Is.EqualTo(Now.Date.AddDays(1).AddHours(12)));
        Assert.That(result[0].Capacity, Is.EqualTo(3));
    }

    [Test]
    public void Converts_Tehran_local_time_to_UTC()
    {
        var schedule = Schedule();
        schedule.TimeZoneId = "Asia/Tehran";
        var result = DeliveryCalendar.BuildSlots(schedule,
            new[] { Rule(DayOfWeek.Sunday, 780, 840) }, Array.Empty<DeliveryScheduleException>(), Now);

        Assert.That(result.Single().StartUtc, Is.EqualTo(new DateTime(2026, 12, 6, 9, 30, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void Rejects_overlapping_rules()
    {
        Assert.Throws<ArgumentException>(() => DeliveryCalendar.BuildSlots(Schedule(),
            new[] { Rule(DayOfWeek.Sunday, 600, 720), Rule(DayOfWeek.Sunday, 660, 780) },
            Array.Empty<DeliveryScheduleException>(), Now));
    }

    [Test]
    public void Rejects_closure_combined_with_replacement_window()
    {
        var date = DateOnly.FromDateTime(Now);
        var exceptions = new[]
        {
            new DeliveryScheduleException { DeliveryScheduleId = 1, Date = date, IsClosed = true },
            new DeliveryScheduleException { DeliveryScheduleId = 1, Date = date, StartMinute = 600, EndMinute = 660, Capacity = 1 }
        };

        Assert.Throws<ArgumentException>(() => DeliveryCalendar.BuildSlots(Schedule(),
            Array.Empty<DeliveryWeeklyRule>(), exceptions, Now));
    }

    [Test]
    public void Rejects_overlapping_date_overrides()
    {
        var date = DateOnly.FromDateTime(Now);
        var exceptions = new[]
        {
            new DeliveryScheduleException { DeliveryScheduleId = 1, Date = date, StartMinute = 600, EndMinute = 720, Capacity = 1 },
            new DeliveryScheduleException { DeliveryScheduleId = 1, Date = date, StartMinute = 660, EndMinute = 780, Capacity = 1 }
        };

        Assert.Throws<ArgumentException>(() => DeliveryCalendar.BuildSlots(Schedule(),
            Array.Empty<DeliveryWeeklyRule>(), exceptions, Now));
    }

    [Test]
    public void Allows_midnight_as_exclusive_end()
    {
        var slot = DeliveryCalendar.BuildSlots(Schedule(), new[] { Rule(DayOfWeek.Sunday, 1380, 1440) },
            Array.Empty<DeliveryScheduleException>(), Now).Single();

        Assert.That(slot.EndUtc, Is.EqualTo(Now.Date.AddDays(1)));
    }

    [Test]
    public void Disabled_schedule_has_no_bookable_slots()
    {
        var schedule = Schedule();
        schedule.IsActive = false;
        Assert.That(DeliveryCalendar.BuildSlots(schedule, new[] { Rule(DayOfWeek.Sunday, 600, 660) },
            Array.Empty<DeliveryScheduleException>(), Now), Is.Empty);
        Assert.That(DeliveryCalendar.IsBookable(schedule, Now.AddHours(2), Now), Is.False);
    }

    [Test]
    public void Rejects_non_UTC_clock()
    {
        Assert.Throws<ArgumentException>(() => DeliveryCalendar.BuildSlots(Schedule(),
            Array.Empty<DeliveryWeeklyRule>(), Array.Empty<DeliveryScheduleException>(), DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)));
    }
}
