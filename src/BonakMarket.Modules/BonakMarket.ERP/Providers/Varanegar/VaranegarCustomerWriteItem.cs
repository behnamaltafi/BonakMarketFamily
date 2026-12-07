using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Providers.Varanegar;

internal sealed class VaranegarCustomerWriteItem
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? CustId { get; init; }
    public string ReferenceCode { get; init; }
    public string FirstName { get; init; }
    public string LastName { get; init; }
    public string StoreName { get; init; }
    public string CustTypeName { get; init; }
    public string CustRegTypeName { get; init; }
    public string CustCtgrName { get; init; }
    public string CustActName { get; init; }
    public string CustLevelName { get; init; }
    public string CityName { get; init; }
    public string Address { get; init; }
    public string Phone { get; init; }
    public string Mobile { get; init; }
    public string CustRegisterNo { get; init; }
    public string Email { get; init; }
    public string PostCode { get; init; }
    public string EconCode { get; init; }
    public string NationalCode { get; init; }
    public string Comment { get; init; }
    [JsonPropertyName("rolecode")]
    public string RoleCode { get; init; }
    public string Latitude { get; init; }
    public string Longitude { get; init; }
}
