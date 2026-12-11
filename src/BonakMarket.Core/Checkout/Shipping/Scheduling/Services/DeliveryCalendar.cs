namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Builds bookable UTC windows from local weekly rules and date exceptions.</summary>
public static class DeliveryCalendar
{
    /// <summary>Produces candidate slots without modifying existing reservations or the database.</summary>
    public static IReadOnlyList<DeliverySlot> BuildSlots(
        DeliverySchedule schedule,
        IEnumerable<DeliveryWeeklyRule> weeklyRules,
        IEnumerable<DeliveryScheduleException> exceptions,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(weeklyRules);
        ArgumentNullException.ThrowIfNull(exceptions);

        if (!schedule.IsActive)
            return Array.Empty<DeliverySlot>();

        var (zone, earliest, lastDate) = GetBookingWindow(schedule, nowUtc);
        var firstDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));
        var weekly = weeklyRules.Where(x => x.IsActive).ToList();
        var overrides = exceptions.ToList();

        ValidateRules(schedule, weekly, overrides);

        var byDay = weekly.ToLookup(x => x.DayOfWeek);
        var byDate = overrides.ToLookup(x => x.Date);
        var slots = new List<DeliverySlot>();

        for (var date = firstDate; date <= lastDate; date = date.AddDays(1))
        {
            var dateOverrides = byDate[date];
            if (dateOverrides.Any(x => x.IsClosed))
                continue;

            var windows = dateOverrides.Any()
                ? dateOverrides.Select(x => (x.StartMinute, x.EndMinute, x.Capacity))
                : byDay[date.DayOfWeek].Select(x => (x.StartMinute, x.EndMinute, x.Capacity));

            foreach (var window in windows.OrderBy(x => x.StartMinute))
            {
                var midnight = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
                var localStart = midnight.AddMinutes(window.StartMinute);
                var localEnd = midnight.AddMinutes(window.EndMinute);

                // Do not guess which UTC instant an ambiguous local boundary represents.
                if (zone.IsInvalidTime(localStart) || zone.IsInvalidTime(localEnd) ||
                    zone.IsAmbiguousTime(localStart) || zone.IsAmbiguousTime(localEnd))
                    continue;

                var start = TimeZoneInfo.ConvertTimeToUtc(localStart, zone);
                var end = TimeZoneInfo.ConvertTimeToUtc(localEnd, zone);

                if (start <= nowUtc || start < earliest || end <= start)
                    continue;

                slots.Add(new DeliverySlot
                {
                    DeliveryScheduleId = schedule.Id,
                    StartUtc = start,
                    EndUtc = end,
                    Capacity = window.Capacity,
                    IsActive = true
                });
            }
        }

        return slots.OrderBy(x => x.StartUtc).ToList();
    }

    /// <summary>Validates whether a materialized slot still falls within the booking policy.</summary>
    public static bool IsBookable(DeliverySchedule schedule, DateTime startUtc, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        if (!schedule.IsActive)
            return false;

        var (zone, earliest, lastDate) = GetBookingWindow(schedule, nowUtc);
        var localDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc), zone));

        return startUtc > nowUtc && startUtc >= earliest && localDate <= lastDate;
    }

    internal static (TimeZoneInfo Zone, DateTime Earliest, DateOnly LastDate) GetBookingWindow(
        DeliverySchedule schedule, DateTime nowUtc)
    {
        if (nowUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("The current time must be UTC.", nameof(nowUtc));

        if (schedule.MaxBookingDays is < 1 or > 90 ||
            schedule.MinimumLeadTimeMinutes is < 0 or > 129600 ||
            schedule.ReservationTimeoutMinutes is < 1 or > 120 ||
            string.IsNullOrWhiteSpace(schedule.TimeZoneId))
        {
            throw new ArgumentException("The booking policy is outside the supported bounds.", nameof(schedule));
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZoneId);
        var firstDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));
        return (zone, nowUtc.AddMinutes(schedule.MinimumLeadTimeMinutes), firstDate.AddDays(schedule.MaxBookingDays - 1));
    }

    private static void ValidateRules(DeliverySchedule schedule, IReadOnlyList<DeliveryWeeklyRule> weekly,
        IReadOnlyList<DeliveryScheduleException> overrides)
    {
        if (weekly.Any(x => x.DeliveryScheduleId != schedule.Id || !Enum.IsDefined(x.DayOfWeek)) ||
            overrides.Any(x => x.DeliveryScheduleId != schedule.Id))
        {
            throw new ArgumentException("Calendar rules must belong to the same schedule and have valid weekdays.");
        }

        foreach (var group in weekly.GroupBy(x => x.DayOfWeek))
        {
            ValidateWindows(group.Select(x => (x.StartMinute, x.EndMinute, x.Capacity)));
        }

        foreach (var group in overrides.GroupBy(x => x.Date))
        {
            if (group.Any(x => x.IsClosed))
            {
                if (group.Count() != 1 || group.Any(x => x.StartMinute != 0 || x.EndMinute != 0 || x.Capacity != 0))
                    throw new ArgumentException("A date closure must be exclusive and have no capacity or time window.");
            }
            else
            {
                ValidateWindows(group.Select(x => (x.StartMinute, x.EndMinute, x.Capacity)));
            }
        }
    }

    private static void ValidateWindows(IEnumerable<(int Start, int End, int Capacity)> windows)
    {
        int previousEnd = 0;
        foreach (var window in windows.OrderBy(x => x.Start))
        {
            if (window.Start < previousEnd || window.Start < 0 || window.Start >= 1440 ||
                window.End <= window.Start || window.End > 1440 || window.Capacity <= 0)
            {
                throw new ArgumentException("Delivery windows must be valid, non-overlapping and have positive capacity.");
            }

            previousEnd = window.End;
        }
    }
}
