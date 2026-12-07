using System.Data;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Core.Stores;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <inheritdoc/>
public sealed class DeliveryScheduleConfigurationService(IDbContextFactory<SmartDbContext> dbFactory,
    IStoreMappingService storeMappings) : IDeliveryScheduleConfigurationService
{
    /// <inheritdoc/>
    public async Task<DeliveryScheduleConfiguration> GetAsync(int storeId, int shippingMethodId,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var schedule = await db.DeliverySchedules.AsNoTracking().SingleOrDefaultAsync(x =>
            x.StoreId == storeId && x.ShippingMethodId == shippingMethodId, cancellationToken);
        if (schedule == null)
            return null;

        var weekly = await db.DeliveryWeeklyRules.AsNoTracking()
            .Where(x => x.DeliveryScheduleId == schedule.Id && x.IsActive)
            .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartMinute)
            .Select(x => new DeliveryWeeklyWindow(x.DayOfWeek, x.StartMinute, x.EndMinute, x.Capacity))
            .ToListAsync(cancellationToken);

        var exceptions = await db.DeliveryScheduleExceptions.AsNoTracking()
            .Where(x => x.DeliveryScheduleId == schedule.Id)
            .OrderBy(x => x.Date).ThenBy(x => x.StartMinute)
            .Select(x => new DeliveryDateWindow(x.Date, x.IsClosed, x.StartMinute, x.EndMinute, x.Capacity))
            .ToListAsync(cancellationToken);

        return new(schedule.StoreId, schedule.ShippingMethodId, schedule.Version, schedule.IsActive,
            schedule.IsSelectionRequired, schedule.MinimumLeadTimeMinutes, schedule.MaxBookingDays,
            schedule.ReservationTimeoutMinutes, schedule.TimeZoneId, weekly, exceptions);
    }

    /// <inheritdoc/>
    public async Task<bool> SaveAsync(DeliveryScheduleConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(configuration.StoreId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(configuration.ShippingMethodId);
        ArgumentOutOfRangeException.ThrowIfNegative(configuration.Version);
        ArgumentNullException.ThrowIfNull(configuration.WeeklyRules);
        ArgumentNullException.ThrowIfNull(configuration.Exceptions);

        if (configuration.WeeklyRules.Count > 168 || configuration.Exceptions.Count > 730 ||
            string.IsNullOrWhiteSpace(configuration.TimeZoneId) || configuration.TimeZoneId.Length > 128 ||
            (configuration.IsActive && configuration.WeeklyRules.Count == 0 &&
                !configuration.Exceptions.Any(x => !x.IsClosed)))
            throw new ArgumentException("The schedule configuration is outside the supported bounds.", nameof(configuration));

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var method = await db.ShippingMethods.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == configuration.ShippingMethodId, cancellationToken);
        if (method == null || !await db.Set<Store>().AnyAsync(x => x.Id == configuration.StoreId, cancellationToken) ||
            method.LimitedToStores && !await storeMappings.AuthorizeAsync(nameof(ShippingMethod), method.Id, configuration.StoreId))
            throw new ArgumentException("The shipping method is not available in the selected store.", nameof(configuration));

        var schedule = await db.DeliverySchedules.SingleOrDefaultAsync(x =>
            x.StoreId == configuration.StoreId && x.ShippingMethodId == configuration.ShippingMethodId,
            cancellationToken);

        bool isNew = schedule == null;
        if ((schedule?.Version ?? 0) != configuration.Version)
            return false;

        var now = DateTime.UtcNow;
        if (!isNew && !string.Equals(schedule.TimeZoneId, configuration.TimeZoneId, StringComparison.Ordinal) &&
            await db.DeliverySlots.AnyAsync(x => x.DeliveryScheduleId == schedule.Id &&
                x.EndUtc > now && x.AllocatedCount > 0, cancellationToken))
            throw new ArgumentException("A time zone cannot be changed while future allocations exist.", nameof(configuration));

        schedule ??= new DeliverySchedule { StoreId = configuration.StoreId, ShippingMethodId = configuration.ShippingMethodId };
        schedule.IsSelectionRequired = configuration.IsSelectionRequired;
        schedule.MinimumLeadTimeMinutes = configuration.MinimumLeadTimeMinutes;
        schedule.MaxBookingDays = configuration.MaxBookingDays;
        schedule.ReservationTimeoutMinutes = configuration.ReservationTimeoutMinutes;
        schedule.TimeZoneId = configuration.TimeZoneId;

        var weekly = configuration.WeeklyRules.Select(x => new DeliveryWeeklyRule
        {
            DeliveryScheduleId = schedule.Id, DayOfWeek = x.DayOfWeek, StartMinute = x.StartMinute,
            EndMinute = x.EndMinute, Capacity = x.Capacity, IsActive = true
        }).ToList();
        var exceptions = configuration.Exceptions.Select(x => new DeliveryScheduleException
        {
            DeliveryScheduleId = schedule.Id, Date = x.Date, IsClosed = x.IsClosed,
            StartMinute = x.StartMinute, EndMinute = x.EndMinute, Capacity = x.Capacity
        }).ToList();

        // Validate inactive drafts too. Calendar validation is the single source of truth
        // for overlaps, closures, capacity, time-zone conversion and policy bounds.
        schedule.IsActive = true;
        DeliveryCalendar.BuildSlots(schedule, weekly, exceptions, now);
        schedule.IsActive = configuration.IsActive;
        schedule.Version = checked(configuration.Version + 1);

        if (isNew)
            db.DeliverySchedules.Add(schedule);

        await db.SaveChangesAsync(cancellationToken);

        // Rules are replaceable configuration; materialized slots and allocations
        // retain their identifiers and history. All changes share the same commit.
        await db.DeliveryWeeklyRules.Where(x => x.DeliveryScheduleId == schedule.Id).ExecuteDeleteAsync(cancellationToken);
        await db.DeliveryScheduleExceptions.Where(x => x.DeliveryScheduleId == schedule.Id).ExecuteDeleteAsync(cancellationToken);

        foreach (var rule in weekly)
            rule.DeliveryScheduleId = schedule.Id;
        foreach (var exception in exceptions)
            exception.DeliveryScheduleId = schedule.Id;

        db.DeliveryWeeklyRules.AddRange(weekly);
        db.DeliveryScheduleExceptions.AddRange(exceptions);
        await db.SaveChangesAsync(cancellationToken);

        await DeliverySlotService.ReconcileAsync(db, schedule, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
