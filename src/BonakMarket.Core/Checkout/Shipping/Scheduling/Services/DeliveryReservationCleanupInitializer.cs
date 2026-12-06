using Microsoft.AspNetCore.Http;
using BonakMarket.Engine.Initialization;
using BonakMarket.Scheduling;

namespace BonakMarket.Core.Checkout.Shipping.Scheduling;

internal sealed class DeliveryReservationCleanupInitializer(ITaskStore store) : IApplicationInitializer
{
    public int Order => 10;
    public bool ThrowOnError => false;
    public int MaxAttempts => 3;

    public ILogger Logger { get; set; } = NullLogger.Instance;

    public async Task InitializeAsync(HttpContext httpContext)
    {
        var task = await store.GetOrAddTaskAsync<DeliveryReservationCleanupTask>(x =>
        {
            x.Name = "Delivery reservation cleanup";
            x.CronExpression = "* * * * *";
            x.Enabled = true;
            x.StopOnError = false;
            x.RunPerMachine = false;
        });

        if (task.Enabled && !task.NextRunUtc.HasValue)
            await store.CalculateFutureSchedulesAsync(new[] { task });
    }

    public Task OnFailAsync(Exception exception, bool willRetry)
    {
        Logger.Warn($"Delivery reservation cleanup registration failed: {exception.GetType().Name}");
        return Task.CompletedTask;
    }
}
