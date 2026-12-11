#nullable enable
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

/// <summary>Reads all rates for an exact mapped ERP product with bounded, complete paging.</summary>
public interface IErpContractPriceProvider : IErpPriceProvider, IErpCatalogApplicationProvider
{
    /// <summary>Read the verified contract-price policy without contacting the source.</summary>
    ErpContractPricingSettings GetContractPricingSettings(ErpConnection connection);

    /// <summary>Retrieve every contract rate for the exact external product, or fail on truncation.</summary>
    Task<IReadOnlyList<ErpPrice>> GetProductPricesAsync(ErpConnection connection, string productId, CancellationToken ct);
}
