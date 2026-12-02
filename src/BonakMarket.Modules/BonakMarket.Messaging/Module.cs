global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;

using System.Runtime.CompilerServices;
using BonakMarket.Engine.Modularity;

[assembly: InternalsVisibleTo("BonakMarket.Core.Tests")]

namespace BonakMarket.Messaging;

internal sealed class Module : ModuleBase
{
    // Preserve durable messages on uninstall; never silently drop queued work.
}
