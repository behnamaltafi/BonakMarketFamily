using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public sealed record ErpStock(string ExternalId, string ProductExternalId,
    string WarehouseId, decimal AvailableQuantity, decimal? UnitsPerPack,
    bool IsBatch, decimal? PublicSalePrice, bool IsAggregate = false)
{
    public string SourcePriceCurrencyCode { get; init; }
    public ErpRialPrices RialPrices { get; init; }
}
