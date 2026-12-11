using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public interface IErpPriceProvider : IErpProvider
{
    Task<ErpPage<ErpPrice>> GetPricesAsync(ErpConnection connection, int skip, int take, CancellationToken ct);
}
