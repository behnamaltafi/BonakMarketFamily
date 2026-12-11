namespace BonakMarket.ERP.Providers.Varanegar;

internal sealed class WarehouseRow
{
    public WarehouseRow() { }
    public int? Id { get; set; }
    public string StockDCCode { get; set; }
    public string StockDCName { get; set; }
    public int? DCRef { get; set; }
}
