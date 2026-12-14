using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Engine;
using BonakMarket.Engine.Initialization;
using BonakMarket.Scheduling;

namespace BonakMarket.Messaging.Tasks;

// Match the native delivery reservation task initializer; keep the existing
// Messaging readiness consumer independent from scheduled task registration.
internal sealed class StockNotificationInitializer(ITaskStore store, IApplicationContext app) : IApplicationInitializer
{
    public int Order => 10;
    public bool ThrowOnError => false;
    public int MaxAttempts => 3;

    public ILogger Logger { get; set; } = NullLogger.Instance;

    public async Task InitializeAsync(HttpContext httpContext)
    {
        if (app.IsInstalled && app.IsWebHost && app.ModuleCatalog.HasModule("BonakMarket.Messaging"))
        {
            await StockNotificationTask.EnsureRegisteredAsync(store);
        }
    }

    public Task OnFailAsync(Exception exception, bool willRetry)
    {
        Logger.LogWarning("Stock notification task registration failed: {ErrorType}", exception.GetType().Name);
        return Task.CompletedTask;
    }
}
