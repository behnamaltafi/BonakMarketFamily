namespace BonakMarket.ERP.Providers.Varanegar;

internal sealed class CategoryRow
{
    public CategoryRow() { }
    public int? Id { get; set; }
    public int? ParentId { get; set; }
    public string GoodsGroupName { get; set; }
    public string GoodsGroupPath { get; set; }
}
