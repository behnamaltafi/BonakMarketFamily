using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public interface IErpProductProvider : IErpProvider
{
    Task<ErpPage<ErpProduct>> GetProductsAsync(ErpConnection connection, int skip, int take, CancellationToken ct);
}
