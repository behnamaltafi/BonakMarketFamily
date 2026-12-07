using System.Text.Json;

namespace BonakMarket.ERP.Providers.Varanegar;

internal sealed class VaranegarCustomerRow
{
    public VaranegarCustomerRow() { }

    public int? CustId { get; set; }
    public string CustCode { get; set; }
    public string OldCode { get; set; }
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public string CustName { get; set; }
    public string StoreName { get; set; }
    public int? DCRef { get; set; }
    public string DCCode { get; set; }
    public string DCName { get; set; }
    public string CustTypeName { get; set; }
    public string CustRegTypeName { get; set; }
    public int? CustCtgrRef { get; set; }
    public string CustCtgrName { get; set; }
    public string CustCtgrCode { get; set; }
    public int? CustActRef { get; set; }
    public string CustActName { get; set; }
    public string CustActCode { get; set; }
    public int? CustLevelRef { get; set; }
    public string CustLevelName { get; set; }
    public string CustLevelCode { get; set; }
    public int? CityRef { get; set; }
    public string CityName { get; set; }
    public string CityCode { get; set; }
    public int? SalePathRef { get; set; }
    public int? SalePathNo { get; set; }
    public string SalePathName { get; set; }
    public string DealerCode { get; set; }
    public string DealerName { get; set; }
    public int? DistPathRef { get; set; }
    public int? DistPathNo { get; set; }
    public string DistPathName { get; set; }
    public string RegionName { get; set; }
    public string AreaName { get; set; }
    public string Address { get; set; }
    public string Phone { get; set; }
    public string Mobile { get; set; }
    public string Email { get; set; }
    public string PostCode { get; set; }
    public string NationalCode { get; set; }
    public string CustRegisterNo { get; set; }
    public string EconCode { get; set; }
    public string CustStatus { get; set; }
    public string Comment { get; set; }
    public int? ParentCustomerId { get; set; }
    public JsonElement IsParent { get; set; }
    public int? ParentType { get; set; }
    public string ParentTypeTitle { get; set; }
    public int? CustomerGroupId { get; set; }
    public string CustomerGroupName { get; set; }
    public decimal? BedCredit { get; set; }
    public decimal? AsnCredit { get; set; }
    public string ModifiedDate { get; set; }
    public string ChangeTimeStamp { get; set; }
}
