namespace BonakMarket.ERP.Contracts;

/// <summary>Explicit customer data for a single ERP create or update operation.</summary>
public sealed record ErpCustomerWriteRequest
{
    public string ReferenceCode { get; init; }
    public string FirstName { get; init; }
    public string LastName { get; init; }
    public string StoreName { get; init; }
    public string TypeName { get; init; }
    public string RegistrationTypeName { get; init; }
    public string CategoryName { get; init; }
    public string ActivityName { get; init; }
    public string LevelName { get; init; }
    public string CityName { get; init; }
    public string Address { get; init; }
    public string Phone { get; init; }
    public string Mobile { get; init; }
    public string RegistrationNumber { get; init; }
    public string Email { get; init; }
    public string PostalCode { get; init; }
    public string EconomicCode { get; init; }
    public string NationalCode { get; init; }
    public string Comment { get; init; }
    public string RoleCode { get; init; }
    public decimal? Latitude { get; init; }
    public decimal? Longitude { get; init; }
}
