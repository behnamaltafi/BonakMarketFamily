#nullable enable
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

/// <summary>Additional capability for explicitly enabled, verified catalog application.</summary>
public interface IErpCatalogApplicationProvider : IErpProductProvider, IErpInventoryProvider
{
    /// <summary>Read and validate the application policy of the selected connection.</summary>
    ErpCatalogApplicationSettings GetApplicationSettings(ErpConnection connection);

    /// <summary>Read stock for known external IDs and exactly one warehouse or verified aggregate.</summary>
    Task<IReadOnlyList<ErpStock>> GetStockForProductsAsync(ErpConnection connection, IReadOnlyList<string> productIds,
        int warehouseId, CancellationToken ct);
}
