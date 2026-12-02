global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;

using BonakMarket.Engine.Modularity;

namespace BonakMarket.Messaging;

internal sealed class Module : ModuleBase
{
    // Preserve durable messages on uninstall; never silently drop queued work.
}
