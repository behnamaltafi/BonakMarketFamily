using System.Threading.Tasks;
using BonakMarket.Engine.Modularity;

namespace BonakMarket.PaymentGateway;

internal sealed class Module : ModuleBase
{
    public override async Task InstallAsync(ModuleInstallationContext context)
    {
        await ImportLanguageResourcesAsync();
        await base.InstallAsync(context);
    }

    public override async Task UninstallAsync()
    {
        // Preserve merchant configuration and all financial records for reconciliation.
        await DeleteLanguageResourcesAsync();
        await base.UninstallAsync();
    }
}
