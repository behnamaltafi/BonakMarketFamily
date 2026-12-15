using System.Threading.Tasks;
using BonakMarket.Engine.Modularity;
using BonakMarket.PaymentGateway.Tasks;
using BonakMarket.Scheduling;
using BonakMarket.Core;
using BonakMarket.Http;

namespace BonakMarket.PaymentGateway;

internal sealed class Module : ModuleBase, IConfigurable
{
    public RouteInfo GetConfigurationRoute()
        => new("Configure", "PaymentGatewayAdmin", new { area = "Admin" });

    public override async Task InstallAsync(ModuleInstallationContext context)
    {
        await ImportLanguageResourcesAsync();
        await PaymentReconciliationTask.EnsureRegisteredAsync(Services.Resolve<ITaskStore>());
        await PaymentRecoveryTask.EnsureRegisteredAsync(Services.Resolve<ITaskStore>());
        await base.InstallAsync(context);
    }

    public override async Task UninstallAsync()
    {
        // Preserve merchant configuration and all financial records for reconciliation.
        await Services.Resolve<ITaskStore>().TryDeleteTaskAsync<PaymentRecoveryTask>();
        await Services.Resolve<ITaskStore>().TryDeleteTaskAsync<PaymentReconciliationTask>();
        await DeleteLanguageResourcesAsync();
        await base.UninstallAsync();
    }
}
