namespace BonakMarket.ERP.Contracts;

/// <summary>Normalized price preview in IRR; not a live product price or an order amount.</summary>
public sealed record ErpRialPrices(decimal? SalePrice, decimal? ConsumerPrice, decimal? ManufacturerPrice)
{
    public string CurrencyCode => "IRR";
}
