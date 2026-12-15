using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;

public sealed record ErpProduct(string ExternalId, string Sku, string Name,
    bool ActiveForSale, bool ActiveForStock, string BrandId, string BrandName,
    string ManufacturerId, string ManufacturerName, string CategoryId,
    string UnitName, string PackUnitName, decimal? UnitsPerPack,
    string Barcode, string Gtin, decimal? PublicSalePrice, decimal? ConsumerPrice,
    decimal? ManufacturerPrice, decimal? Tax, decimal? Charge, string SourceModifiedDate = null)
{
    /// <summary>Declared source price unit; null means unverified.</summary>
    public string SourcePriceCurrencyCode { get; init; }
    public ErpRialPrices RialPrices { get; init; }
}
