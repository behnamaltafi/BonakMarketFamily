#nullable enable

namespace BonakMarket.Core.Common.Services;

/// <summary>Shared geography rules for selectable cities and optional coordinates.</summary>
public static class AddressGeography
{
    /// <summary>Accepts a missing coordinate pair or two coordinates within their inclusive geographic bounds.</summary>
    public static bool HasValidCoordinates(decimal? latitude, decimal? longitude)
        => latitude.HasValue == longitude.HasValue &&
            latitude is not (< -90 or > 90) && longitude is not (< -180 or > 180);

    /// <summary>Restricts cities to the published province in the specified country.</summary>
    public static IQueryable<City> SelectableCities(IQueryable<City> cities, int countryId, int provinceId)
        => cities.Where(c => c.StateProvinceId == provinceId && c.Published &&
            c.StateProvince.Published && c.StateProvince.CountryId == countryId);
}
