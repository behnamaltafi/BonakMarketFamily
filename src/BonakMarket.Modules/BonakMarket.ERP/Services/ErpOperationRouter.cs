using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

public sealed class ErpOperationRouter(SmartDbContext db, ErpProviderResolver providers)
{
    public void Validate(ErpOperationConfiguration route, ErpConnection connection)
    {
        if (!string.Equals(route.CompanyCode, connection.CompanyCode, StringComparison.OrdinalIgnoreCase))
            throw new ErpIntegrationException("connection_company_mismatch");
        if (!providers.Supports(connection.Provider, ErpOperations.Capability(route.Operation)))
            throw new ErpIntegrationException("unsupported_provider_operation");
        if (route.ScheduleEnabled && !ErpOperations.ScheduledOperations.Contains(route.Operation))
            throw new ErpIntegrationException("operation_schedule_not_supported");
        if (route.Enabled && (route.Operation is "PublicPriceSync" or "DraftStockSync" or "LiveStockSync"))
        {
            var policy = providers.Resolve<IErpCatalogApplicationProvider>(connection.Provider).GetApplicationSettings(connection);
            if ((route.Operation == "PublicPriceSync" && !policy.EnablePublicPriceSync) ||
                (route.Operation == "DraftStockSync" && !policy.EnableDraftStockSync) ||
                (route.Operation == "LiveStockSync" && !policy.EnableLiveStockSync))
                throw new ErpIntegrationException("catalog_application_disabled");
        }
        if (route.Enabled && route.Operation == "ContractPriceSync" &&
            (!providers.Resolve<IErpContractPriceProvider>(connection.Provider).GetContractPricingSettings(connection).Enabled ||
                !route.ScheduleEnabled || route.BatchSize > 10))
            throw new ErpIntegrationException("erp_contract_price_policy_unverified");
        if (route.BatchSize is < 1 or > 100 || route.IntervalMinutes is < 1 or > 10080)
            throw new ErpIntegrationException("invalid_operation_schedule");
    }

    public async Task<(ErpOperationConfiguration Route, ErpConnection Connection)> ResolveAsync(
        string company, string operation, CancellationToken ct)
    {
        var route = await db.Set<ErpOperationConfiguration>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyCode == company && x.Operation == operation, ct);
        if (route == null || !route.Enabled) throw new ErpIntegrationException("operation_not_configured");
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == route.ConnectionId, ct);
        if (connection == null || !connection.Enabled) throw new ErpIntegrationException("connection_disabled");
        Validate(route, connection);
        return (route, connection);
    }
}
