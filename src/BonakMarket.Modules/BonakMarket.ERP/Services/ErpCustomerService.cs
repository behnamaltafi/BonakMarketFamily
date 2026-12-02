using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Infrastructure;

namespace BonakMarket.ERP.Services;

/// <summary>Company-scoped customer operations. Does not authenticate or modify local customers.</summary>
public sealed class ErpCustomerService(ErpOperationRouter router, ErpProviderResolver providers, ErpOperationLock locks)
{
    public async Task<ErpPage<ErpCustomer>> GetCustomersAsync(string companyCode, int skip, int take, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Customers", ct);
        return await providers.Resolve<IErpCustomerProvider>(c.Provider).GetCustomersAsync(c, skip, take, ct);
    }

    public async Task<IReadOnlyList<ErpCustomer>> FindCustomerByMobileAsync(string companyCode, string mobile, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Customers", ct);
        return await providers.Resolve<IErpCustomerProvider>(c.Provider).FindCustomerByMobileAsync(c, mobile, ct);
    }

    public async Task<IReadOnlyList<ErpCustomer>> FindCustomerByNationalCodeAsync(string companyCode, string nationalCode, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Customers", ct);
        return await providers.Resolve<IErpCustomerProvider>(c.Provider).FindCustomerByNationalCodeAsync(c, nationalCode, ct);
    }

    public async Task<IReadOnlyList<ErpCustomer>> FindCustomerByIdAsync(string companyCode, string externalId, CancellationToken ct)
    {
        var (_, c) = await router.ResolveAsync(companyCode, "Customers", ct);
        return await providers.Resolve<IErpCustomerProvider>(c.Provider).FindCustomerByIdAsync(c, externalId, ct);
    }

    public async Task<ErpCustomerWriteResult> CreateCustomerAsync(string companyCode, ErpCustomerWriteRequest customer, CancellationToken ct)
    {
        var initial = await router.ResolveAsync(companyCode, "Customers", ct);
        // Reuse the company lock also used by route and connection edits.
        await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var current = await router.ResolveAsync(companyCode, "Customers", ct);
        if (initial.Route.Revision != current.Route.Revision || initial.Connection.ConfigurationVersion != current.Connection.ConfigurationVersion ||
            initial.Connection.Id != current.Connection.Id)
            throw new ErpIntegrationException("operation_connection_mismatch");
        return await providers.Resolve<IErpCustomerProvider>(current.Connection.Provider).CreateCustomerAsync(current.Connection, customer, ct);
    }

    public async Task<ErpCustomerWriteResult> UpdateCustomerAsync(string companyCode, string externalId, ErpCustomerWriteRequest customer, CancellationToken ct)
    {
        var initial = await router.ResolveAsync(companyCode, "Customers", ct);
        await using var lease = await locks.AcquireAsync(ErpOperationLock.ProductsKey(initial.Route.CompanyCode), ct);
        var current = await router.ResolveAsync(companyCode, "Customers", ct);
        if (initial.Route.Revision != current.Route.Revision || initial.Connection.ConfigurationVersion != current.Connection.ConfigurationVersion ||
            initial.Connection.Id != current.Connection.Id)
            throw new ErpIntegrationException("operation_connection_mismatch");
        return await providers.Resolve<IErpCustomerProvider>(current.Connection.Provider).UpdateCustomerAsync(current.Connection, externalId, customer, ct);
    }
}
