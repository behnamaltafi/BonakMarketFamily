namespace BonakMarket.ERP.Providers.Varanegar;

internal sealed class PriceRow
{
    public PriceRow() { }
    public int? Id { get; set; }
    public int? GoodsRef { get; set; }
    public int? Code { get; set; }
    public string StartDate { get; set; }
    public string EndDate { get; set; }
    public decimal? SalePrice { get; set; }
    public decimal? UserPrice { get; set; }
    public decimal? ManufacturerPrice { get; set; }
    public int? DCRef { get; set; }
    public int? CustRef { get; set; }
    public int? CustCtgrRef { get; set; }
    public int? CustActRef { get; set; }
    public int? CustLevelRef { get; set; }
    public int? PaymentTypeRef { get; set; }
    public int? PaymentUsanceRef { get; set; }
    public int? OrderTypeRef { get; set; }
    public int? StateRef { get; set; }
    public int? CountyRef { get; set; }
    public int? AreaRef { get; set; }
    public int? MainCustTypeRef { get; set; }
    public int? SubCustTypeRef { get; set; }
}
