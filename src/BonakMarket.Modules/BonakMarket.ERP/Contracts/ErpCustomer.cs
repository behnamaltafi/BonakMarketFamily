namespace BonakMarket.ERP.Contracts;

/// <summary>Customer information from the configured ERP source, not a local account.</summary>
public sealed record ErpCustomer
{
    public string ExternalId { get; init; }
    public string Code { get; init; }
    public string OldCode { get; init; }
    public string FirstName { get; init; }
    public string LastName { get; init; }
    public string Name { get; init; }
    public string StoreName { get; init; }
    public string DistributionId { get; init; }
    public string DistributionCode { get; init; }
    public string DistributionName { get; init; }
    public string TypeName { get; init; }
    public string RegistrationTypeName { get; init; }
    public string CategoryId { get; init; }
    public string CategoryName { get; init; }
    public string CategoryCode { get; init; }
    public string ActivityId { get; init; }
    public string ActivityName { get; init; }
    public string ActivityCode { get; init; }
    public string LevelId { get; init; }
    public string LevelName { get; init; }
    public string LevelCode { get; init; }
    public string CityId { get; init; }
    public string CityName { get; init; }
    public string CityCode { get; init; }
    public string SalePathId { get; init; }
    public int? SalePathNumber { get; init; }
    public string SalePathName { get; init; }
    public string DealerCode { get; init; }
    public string DealerName { get; init; }
    public string DistributionPathId { get; init; }
    public int? DistributionPathNumber { get; init; }
    public string DistributionPathName { get; init; }
    public string RegionName { get; init; }
    public string AreaName { get; init; }
    public string Address { get; init; }
    public string Phone { get; init; }
    public string Mobile { get; init; }
    public string Email { get; init; }
    public string PostalCode { get; init; }
    public string NationalCode { get; init; }
    public string RegistrationNumber { get; init; }
    public string EconomicCode { get; init; }
    public string Status { get; init; }
    public string Comment { get; init; }
    public string ParentCustomerId { get; init; }
    public bool? IsParent { get; init; }
    public int? ParentType { get; init; }
    public string ParentTypeTitle { get; init; }
    public string CustomerGroupId { get; init; }
    public string CustomerGroupName { get; init; }
    public decimal? DebtCredit { get; init; }
    public decimal? DocumentCredit { get; init; }
    public string SourceModifiedDate { get; init; }
    public string SourceChangeTimestamp { get; init; }
}
