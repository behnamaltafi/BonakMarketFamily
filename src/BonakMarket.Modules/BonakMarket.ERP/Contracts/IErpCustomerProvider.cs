#nullable enable

using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

/// <summary>Optional customer capability implemented by an ERP adapter.</summary>
public interface IErpCustomerProvider : IErpProvider
{
    /// <summary>Reads a bounded page of customers.</summary>
    Task<ErpPage<ErpCustomer>> GetCustomersAsync(ErpConnection connection, int skip, int take, CancellationToken ct);

    // Lookups return zero, one or two candidates. Two means ambiguous, never select the first automatically.
    /// <summary>Returns candidates matching the mobile number.</summary>
    Task<IReadOnlyList<ErpCustomer>> FindCustomerByMobileAsync(ErpConnection connection, string mobile, CancellationToken ct);
    /// <summary>Returns candidates matching the national code.</summary>
    Task<IReadOnlyList<ErpCustomer>> FindCustomerByNationalCodeAsync(ErpConnection connection, string nationalCode, CancellationToken ct);
    /// <summary>Returns candidates matching the external customer identifier.</summary>
    Task<IReadOnlyList<ErpCustomer>> FindCustomerByIdAsync(ErpConnection connection, string externalId, CancellationToken ct);
    /// <summary>Validate create configuration and fields without making any network request.</summary>
    void ValidateCustomerCreation(ErpConnection connection, ErpCustomerWriteRequest customer);
    /// <summary>Submits a customer creation request to the provider.</summary>
    Task<ErpCustomerWriteResult> CreateCustomerAsync(ErpConnection connection, ErpCustomerWriteRequest customer, CancellationToken ct);
    /// <summary>Submits a customer update for the specified external identifier.</summary>
    Task<ErpCustomerWriteResult> UpdateCustomerAsync(ErpConnection connection, string externalId, ErpCustomerWriteRequest customer, CancellationToken ct);
}
