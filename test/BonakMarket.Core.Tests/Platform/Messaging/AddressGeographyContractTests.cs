using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using BonakMarket.Identity.Controllers;
using BonakMarket.Identity.Models;
using BonakMarket.Identity.Queries;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.Core.Common;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class AddressGeographyContractTests
{
    [Test]
    public void Omitted_coordinates_are_distinguished_from_explicit_null()
    {
        var omitted = JsonSerializer.Deserialize<AddressUpdateRequest>("{}");
        var cleared = JsonSerializer.Deserialize<AddressUpdateRequest>("{\"Latitude\":null,\"Longitude\":null}");
        Assert.That(omitted.LatitudeSpecified, Is.False);
        Assert.That(omitted.LongitudeSpecified, Is.False);
        Assert.That(cleared.LatitudeSpecified, Is.True);
        Assert.That(cleared.LongitudeSpecified, Is.True);
    }

    [Test]
    public void Different_coordinates_are_not_equal_for_native_address_matching()
    {
        var first = new Address { City = "Tehran", CityId = 1, Latitude = 35.7m, Longitude = 51.3m };
        var second = (Address)first.Clone();
        Assert.That(first.Equals(second), Is.True);
        second.Latitude = 35.8m;
        Assert.That(first.Equals(second), Is.False);
    }

    [TestCase(typeof(CustomerAddressDto))]
    [TestCase(typeof(OrderAddressDto))]
    public void Address_responses_expose_geography(System.Type contract)
    {
        Assert.That(contract.GetProperty("CityId")?.PropertyType, Is.EqualTo(typeof(int?)));
        Assert.That(contract.GetProperty("Latitude")?.PropertyType, Is.EqualTo(typeof(decimal?)));
        Assert.That(contract.GetProperty("Longitude")?.PropertyType, Is.EqualTo(typeof(decimal?)));
    }

    [Test]
    public void Public_locations_require_published_parent_and_city_in_country()
    {
        var province = new StateProvince { Id = 1, CountryId = 10, Published = true, Name = "A" };
        var hidden = new StateProvince { Id = 2, CountryId = 10, Published = false, Name = "B" };
        var other = new StateProvince { Id = 3, CountryId = 20, Published = true, Name = "C" };
        var empty = new StateProvince { Id = 4, CountryId = 10, Published = true, Name = "D" };
        var cities = new[]
        {
            new City { Id = 1, StateProvinceId = 1, StateProvince = province, Published = true, Name = "First", DisplayOrder = 2 },
            new City { Id = 2, StateProvinceId = 1, StateProvince = province, Published = true, Name = "Second", DisplayOrder = 1 },
            new City { Id = 3, StateProvinceId = 1, StateProvince = province, Published = false, Name = "Hidden" },
            new City { Id = 4, StateProvinceId = 2, StateProvince = hidden, Published = true, Name = "Hidden parent" },
            new City { Id = 5, StateProvinceId = 3, StateProvince = other, Published = true, Name = "Other country" }
        }.AsQueryable();
        var request = new LocationListRequest();

        Assert.That(LocationQueries.Provinces(new[] { province, hidden, other, empty }.AsQueryable(), cities, 10, request)
            .Select(x => x.Id).ToArray(), Is.EqualTo(new[] { 1 }));
        Assert.That(LocationQueries.Cities(cities, 10, 1, request).Select(x => x.Id).ToArray(), Is.EqualTo(new[] { 2, 1 }));
        Assert.That(LocationQueries.Cities(cities, 10, 2, request).ToArray(), Is.Empty);
        Assert.That(LocationQueries.Cities(cities, 10, 3, request).ToArray(), Is.Empty);
        request.Id = 1;
        Assert.That(LocationQueries.Cities(cities, 10, 1, request).Select(x => x.Id).ToArray(), Is.EqualTo(new[] { 1 }));
    }

    [TestCase(nameof(LocationController.Provinces), "provinces")]
    [TestCase(nameof(LocationController.Cities), "provinces/{provinceId:int}/cities")]
    public void Location_routes_are_public(string method, string route)
    {
        var action = typeof(LocationController).GetMethod(method);
        Assert.That(action.GetCustomAttributes(typeof(AllowAnonymousAttribute), true), Is.Not.Empty);
        Assert.That(((HttpGetAttribute)action.GetCustomAttributes(typeof(HttpGetAttribute), true)[0]).Template, Is.EqualTo(route));
    }
}
