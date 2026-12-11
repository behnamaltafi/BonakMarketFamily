using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public interface IErpInventoryProvider : IErpProvider
{
    Task<ErpPage<ErpStock>> GetInventoryAsync(ErpConnection connection, int skip, int take, CancellationToken ct);
}
