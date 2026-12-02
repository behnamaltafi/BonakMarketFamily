global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;

using System.Runtime.CompilerServices;
using BonakMarket.Engine.Modularity;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Http;

[assembly: InternalsVisibleTo("BonakMarket.Core.Tests")]

namespace BonakMarket.Messaging;

internal sealed class Module : ModuleBase, IConfigurable
{
    public override async Task InstallAsync(ModuleInstallationContext context)
    {
        await ImportLanguageResourcesAsync();
        await TrySaveSettingsAsync<MessagingSettings>();
        await base.InstallAsync(context);
    }

    public RouteInfo GetConfigurationRoute() => new("Configure", "MessagingAdmin", new { area = "Admin" });

    // Preserve durable messages on uninstall; never silently drop queued work.
}
