using System.Threading;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Scheduling;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

/// <summary>Refreshes rolling calendars independently of customer read requests.</summary>
public sealed class DeliverySlotRefreshTask(SmartDbContext db, IDeliverySlotService slots) : ITask
{
    /// <summary>Gets or sets the native logger.</summary>
    public ILogger Logger { get; set; } = NullLogger.Instance;

    /// <inheritdoc/>
    public async Task Run(TaskExecutionContext ctx, CancellationToken cancelToken = default)
    {
        var schedules = await db.DeliverySchedules.AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.StoreId, x.ShippingMethodId })
            .ToListAsync(cancelToken);

        foreach (var schedule in schedules)
        {
            cancelToken.ThrowIfCancellationRequested();

            try
            {
                await slots.RefreshAsync(schedule.StoreId, schedule.ShippingMethodId, cancelToken);
            }
            catch (OperationCanceledException) when (cancelToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, $"Delivery calendar {schedule.Id} refresh deferred.");
            }
        }
    }
}
