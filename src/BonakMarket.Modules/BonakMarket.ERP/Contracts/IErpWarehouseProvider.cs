using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public interface IErpWarehouseProvider : IErpProvider
{
    Task<ErpPage<ErpWarehouse>> GetWarehousesAsync(ErpConnection connection, int skip, int take, CancellationToken ct);
}
