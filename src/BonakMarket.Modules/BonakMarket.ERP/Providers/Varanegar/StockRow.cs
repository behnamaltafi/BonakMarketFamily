namespace BonakMarket.ERP.Providers.Varanegar;

internal sealed class StockRow
{
    public StockRow() { }
    public int? Id { get; set; }
    public int? GoodsRef { get; set; }
    public int? StockDCRef { get; set; }
    public decimal? OnHandQty { get; set; }
    public decimal? CartonType { get; set; }
    public bool? IsBatch { get; set; }
    public decimal? SalePrice { get; set; }
}
