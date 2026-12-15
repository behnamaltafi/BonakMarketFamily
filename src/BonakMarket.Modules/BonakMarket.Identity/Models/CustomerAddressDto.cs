#nullable enable
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace BonakMarket.Identity.Models;

public sealed record CustomerAddressDto(int Id, string? FirstName, string? LastName, int? CountryId,
    int? StateProvinceId, string? City, string? Address1, string? Address2, string? ZipPostalCode,
    string? PhoneNumber, string? CountryName, string? StateProvinceName, bool IsDefaultBilling,
    bool IsDefaultShipping, string? Salutation, string? Title, string? Company, string? FaxNumber,
    int? CityId = null, decimal? Latitude = null, decimal? Longitude = null);
