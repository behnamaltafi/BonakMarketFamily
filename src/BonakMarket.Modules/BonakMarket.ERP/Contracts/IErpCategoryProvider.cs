using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public interface IErpCategoryProvider : IErpProvider
{
    Task<ErpPage<ErpCategory>> GetCategoriesAsync(ErpConnection connection, int skip, int take, CancellationToken ct);
}
