namespace BonakMarket.ERP.Providers.Varanegar;

// The wire models deliberately retain the exact names and nullable numeric
// values of the supplier document. Missing critical fields fail validation.
internal sealed class ProductRow
{
    public ProductRow() { }
    public int? Id { get; set; }
    public string GoodsCode { get; set; }
    public string GoodsName { get; set; }
    public int? BrandRef { get; set; }
    public string BrandName { get; set; }
    public int? ManufacturerRef { get; set; }
    public string ManufacturerName { get; set; }
    public int? GoodsGroupRef { get; set; }
    public string UnitName { get; set; }
    public string PackUnitName { get; set; }
    public decimal? CartonType { get; set; }
    public string DefaultBarcode { get; set; }
    public string Barcode1 { get; set; }
    public string GTIN { get; set; }
    public decimal? SalePrice { get; set; }
    public decimal? UserPrice { get; set; }
    public decimal? ManufacturerPrice { get; set; }
    public decimal? Tax { get; set; }
    public decimal? Charge { get; set; }
    public string ModifiedDate { get; set; }
    public int? NoSaleFlag { get; set; }
    public int? NoStockFlag { get; set; }
}
