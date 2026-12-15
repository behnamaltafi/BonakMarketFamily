using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using NUnit.Framework;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Configuration;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;

namespace BonakMarket.Core.Tests.Common;

[TestFixture]
public sealed class AddressGeographyValidationTests : ServiceTestBase
{
    [TestCase(null, null, true)]
    [TestCase(0, 0, true)]
    [TestCase(-90, -180, true)]
    [TestCase(90, 180, true)]
    [TestCase(91, 0, false)]
    [TestCase(-91, 0, false)]
    [TestCase(0, 181, false)]
    [TestCase(0, -181, false)]
    [TestCase(null, 0, false)]
    [TestCase(0, null, false)]
    public async Task Native_address_validation_checks_coordinate_pair(int? latitude, int? longitude, bool expected)
    {
        await using var db = CreateIsolatedDbContext();
        var address = CreateAddress();
        address.Latitude = latitude;
        address.Longitude = longitude;

        Assert.That(AddressGeography.HasValidCoordinates(address.Latitude, address.Longitude), Is.EqualTo(expected));
        Assert.That(await CreateService(db).IsAddressValidAsync(address), Is.EqualTo(expected));
    }

    [Test]
    public async Task Native_address_validation_requires_published_city_in_selected_province_and_country()
    {
        await using var db = CreateIsolatedDbContext();
        var country = new Country { Name = "Iran", TwoLetterIsoCode = "IR", Published = true };
        var otherCountry = new Country { Name = "Other", TwoLetterIsoCode = "ZZ", Published = true };
        db.Countries.AddRange(country, otherCountry);
        await db.SaveChangesAsync();

        var province = new StateProvince { Name = "Tehran", CountryId = country.Id, Published = true };
        var otherProvince = new StateProvince { Name = "Other province", CountryId = country.Id, Published = true };
        var hiddenProvince = new StateProvince { Name = "Hidden province", CountryId = country.Id, Published = false };
        db.StateProvinces.AddRange(province, otherProvince, hiddenProvince);
        await db.SaveChangesAsync();

        var city = new City { Name = "Tehran", StateProvinceId = province.Id, Published = true };
        var hiddenCity = new City { Name = "Hidden city", StateProvinceId = province.Id, Published = false };
        var hiddenParentCity = new City { Name = "Hidden parent city", StateProvinceId = hiddenProvince.Id, Published = true };
        db.Cities.AddRange(city, hiddenCity, hiddenParentCity);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var address = CreateAddress();
        address.CountryId = country.Id;
        address.StateProvinceId = province.Id;
        address.CityId = city.Id;
        Assert.That(await service.IsAddressValidAsync(address), Is.True);

        address.CityId = hiddenCity.Id;
        Assert.That(await service.IsAddressValidAsync(address), Is.False);
        address.CityId = int.MaxValue;
        Assert.That(await service.IsAddressValidAsync(address), Is.False);
        address.CityId = 0;
        Assert.That(await service.IsAddressValidAsync(address), Is.False);

        address.CityId = city.Id;
        address.StateProvinceId = otherProvince.Id;
        Assert.That(await service.IsAddressValidAsync(address), Is.False);
        address.StateProvinceId = null;
        Assert.That(await service.IsAddressValidAsync(address), Is.False);

        address.StateProvinceId = province.Id;
        address.CountryId = otherCountry.Id;
        Assert.That(await service.IsAddressValidAsync(address), Is.False);
        address.CountryId = null;
        Assert.That(await service.IsAddressValidAsync(address), Is.False);

        address.CountryId = country.Id;
        address.StateProvinceId = hiddenProvince.Id;
        address.CityId = hiddenParentCity.Id;
        Assert.That(await service.IsAddressValidAsync(address), Is.False);

        // Text-only legacy addresses do not acquire a new CityId requirement.
        address.StateProvinceId = province.Id;
        address.CityId = null;
        Assert.That(await service.IsAddressValidAsync(address), Is.True);
    }

    private static Address CreateAddress() => new()
    {
        FirstName = "Test",
        LastName = "Customer",
        Email = "customer@example.test",
        City = "Tehran",
        Address1 = "Test street",
        ZipPostalCode = "1234567890",
        PhoneNumber = "09123456789"
    };

    private static AddressService CreateService(SmartDbContext db)
        => new(db, null, null, null, new AddressSettings
        {
            // Geography integrity must not be bypassed by disabling optional native fields.
            CountryEnabled = false,
            StateProvinceEnabled = false
        });

    private SmartDbContext CreateIsolatedDbContext()
    {
        var fixtureOptions = DbContext.GetService<IDbContextOptions>();
        var options = new DbContextOptionsBuilder<SmartDbContext>((DbContextOptions<SmartDbContext>)fixtureOptions)
            .UseInMemoryDatabase(nameof(AddressGeographyValidationTests), new InMemoryDatabaseRoot())
            .Options;

        return new SmartDbContext(options);
    }
}
