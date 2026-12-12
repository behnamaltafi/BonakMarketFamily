using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Data;
using BonakMarket.Core.Stores;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Behpardakht;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.Scheduling;

namespace BonakMarket.PaymentGateway.Tasks;

/// <summary>Opt-in reconciliation of verified payments and documented provider recovery.</summary>
public sealed class PaymentRecoveryTask(SmartDbContext db, IServiceScopeFactory scopes) : ITask
{
    private const int PageSize = 50;
    private static readonly TimeSpan MinimumAge = TimeSpan.FromMinutes(2);
    public ILogger Logger { get; set; } = NullLogger.Instance;

    public async Task Run(TaskExecutionContext ctx, CancellationToken cancelToken = default)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer")
        {
            return;
        }

        var cutoff = DateTime.UtcNow - MinimumAge;
        var query = PaymentGatewayCatalog.FilterAttempts(db.Set<PaymentAttempt>().AsNoTracking())
            .Where(x => x.HoldsOrderReservation && x.ApplicationStatus == PaymentApplicationStatus.NotApplied &&
                x.UpdatedOnUtc <= cutoff && (x.Status == PaymentAttemptStatus.Succeeded ||
                (x.ProviderSystemName == ZarinpalProvider.SystemName && x.Authority != null &&
                    (x.Status == PaymentAttemptStatus.AwaitingPayment || x.Status == PaymentAttemptStatus.Unknown ||
                     x.Status == PaymentAttemptStatus.Verifying)) ||
                ((x.ProviderSystemName == BehpardakhtProvider.SystemName || x.ProviderSystemName == PardakhtNovinProvider.SystemName) &&
                    x.ConfirmationStartedOnUtc.HasValue &&
                    (x.Status == PaymentAttemptStatus.Unknown || x.Status == PaymentAttemptStatus.Verifying))));
        int lastId = 0;
        while (true)
        {
            var page = await query.Where(x => x.Id > lastId).OrderBy(x => x.Id).Take(PageSize)
                .Select(x => new { x.Id, x.PublicId, x.StoreId, x.ProviderSystemName }).ToListAsync(cancelToken);
            if (page.Count == 0)
            {
                break;
            }

            foreach (var item in page)
            {
                cancelToken.ThrowIfCancellationRequested();
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var scopedDb = scope.ServiceProvider.GetRequiredService<SmartDbContext>();
                    var store = await scopedDb.Set<Store>().AsNoTracking().SingleOrDefaultAsync(
                        x => x.Id == item.StoreId, cancelToken);
                    if (store == null)
                    {
                        continue;
                    }
                    var storeContext = scope.ServiceProvider.GetRequiredService<IStoreContext>();
                    storeContext.CurrentStore = store;
                    try
                    {
                        await scope.ServiceProvider.GetRequiredService<PaymentRecoveryWorker>()
                            .RecoverAsync(item.StoreId, item.PublicId, item.ProviderSystemName, cutoff, cancelToken);
                    }
                    finally
                    {
                        storeContext.CurrentStore = null;
                    }
                }
                catch (Exception) when (!cancelToken.IsCancellationRequested)
                {
                    // Do not log PSP payloads, credentials or customer information.
                    Logger.LogWarning("Payment recovery failed for attempt {AttemptId}.", item.Id);
                }
            }

            lastId = page[^1].Id;
        }
    }

    internal static async Task EnsureRegisteredAsync(ITaskStore store)
    {
        var task = await store.GetOrAddTaskAsync<PaymentRecoveryTask>(x =>
        {
            x.Name = "Verified payment recovery";
            x.CronExpression = "*/2 * * * *";
            x.Enabled = false;
            x.StopOnError = false;
            x.RunPerMachine = false;
        });
        if (task.Enabled && !task.NextRunUtc.HasValue)
        {
            await store.CalculateFutureSchedulesAsync(new[] { task });
        }
    }
}
