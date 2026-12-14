global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;

using System.Runtime.CompilerServices;
using BonakMarket.Engine.Modularity;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Http;
using BonakMarket.Core;
using BonakMarket.Scheduling;
using BonakMarket.Messaging.Tasks;

[assembly: InternalsVisibleTo("BonakMarket.Core.Tests")]

namespace BonakMarket.Messaging;

internal sealed class Module : ModuleBase, IConfigurable
{
    public override async Task InstallAsync(ModuleInstallationContext context)
    {
        await ImportLanguageResourcesAsync();
        await TrySaveSettingsAsync<MessagingSettings>();
        await MessagingCleanupTask.EnsureRegisteredAsync(Services.Resolve<ITaskStore>());
        await StockNotificationTask.EnsureRegisteredAsync(Services.Resolve<ITaskStore>());
        await base.InstallAsync(context);
    }

    public override async Task UninstallAsync()
    {
        await Services.Resolve<ITaskStore>().TryDeleteTaskAsync<StockNotificationTask>();
        await Services.Resolve<ITaskStore>().TryDeleteTaskAsync<MessagingCleanupTask>();
        await base.UninstallAsync();
    }

    public RouteInfo GetConfigurationRoute() => new("Configure", "MessagingAdmin", new { area = "Admin" });

    // Preserve durable messages on uninstall; never silently drop queued work.
}
