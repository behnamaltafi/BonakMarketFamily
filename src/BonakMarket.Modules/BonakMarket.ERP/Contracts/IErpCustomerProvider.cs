using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

/// <summary>Optional customer capability implemented by an ERP adapter.</summary>
public interface IErpCustomerProvider : IErpProvider
{
    Task<ErpPage<ErpCustomer>> GetCustomersAsync(ErpConnection connection, int skip, int take, CancellationToken ct);

    // Lookups return zero, one or two candidates. Two means ambiguous, never select the first automatically.
    Task<IReadOnlyList<ErpCustomer>> FindCustomerByMobileAsync(ErpConnection connection, string mobile, CancellationToken ct);
    Task<IReadOnlyList<ErpCustomer>> FindCustomerByNationalCodeAsync(ErpConnection connection, string nationalCode, CancellationToken ct);
    Task<IReadOnlyList<ErpCustomer>> FindCustomerByIdAsync(ErpConnection connection, string externalId, CancellationToken ct);
    /// <summary>Validate create configuration and fields without making any network request.</summary>
    void ValidateCustomerCreation(ErpConnection connection, ErpCustomerWriteRequest customer);
    Task<ErpCustomerWriteResult> CreateCustomerAsync(ErpConnection connection, ErpCustomerWriteRequest customer, CancellationToken ct);
    Task<ErpCustomerWriteResult> UpdateCustomerAsync(ErpConnection connection, string externalId, ErpCustomerWriteRequest customer, CancellationToken ct);
}
