#nullable enable
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace BonakMarket.Identity.Models;

public sealed class AddressUpdateRequest
{
    [StringLength(225)] public string? FirstName { get; set; }
    [StringLength(225)] public string? LastName { get; set; }
    [StringLength(100)] public string? PhoneNumber { get; set; }
    [StringLength(50)] public string? Salutation { get; set; }
    [StringLength(100)] public string? Title { get; set; }
    [StringLength(255)] public string? Company { get; set; }
    [StringLength(100)] public string? FaxNumber { get; set; }
    public int? StateProvinceId { get; set; }
    public int? CityId { get; set; }
    private decimal? _latitude;
    private decimal? _longitude;
    [JsonIgnore] public bool LatitudeSpecified { get; private set; }
    [JsonIgnore] public bool LongitudeSpecified { get; private set; }
    public decimal? Latitude { get => _latitude; set { _latitude = value; LatitudeSpecified = true; } }
    public decimal? Longitude { get => _longitude; set { _longitude = value; LongitudeSpecified = true; } }
    [StringLength(100)] public string? City { get; set; }
    [StringLength(500)] public string? Address1 { get; set; }
    [StringLength(500)] public string? Address2 { get; set; }
    [StringLength(50)] public string? ZipPostalCode { get; set; }
    public bool IsDefault { get; set; }
}
