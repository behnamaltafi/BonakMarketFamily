using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;

namespace BonakMarket.Core.Tests.Common;

[TestFixture]
public class IranGeographySeedTests : ServiceTestBase
{
    [Test]
    public async Task Repeated_seed_reuses_iran_and_tehran()
    {
        var iran = new Country
        {
            Name = "Iran", TwoLetterIsoCode = "IR", ThreeLetterIsoCode = "IRN",
            NumericIsoCode = 364, Published = true, AllowsBilling = true, AllowsShipping = true
        };
        DbContext.Countries.Add(iran);
        await DbContext.SaveChangesAsync();
        var province = new StateProvince { CountryId = iran.Id, Name = "Tehran", Published = true };
        DbContext.StateProvinces.Add(province);
        await DbContext.SaveChangesAsync();

        await IranGeographySeed.SeedAsync(DbContext, CancellationToken.None);
        await IranGeographySeed.SeedAsync(DbContext, CancellationToken.None);

        Assert.That(await DbContext.Countries.CountAsync(c => c.TwoLetterIsoCode == "IR"), Is.EqualTo(1));
        Assert.That(await DbContext.StateProvinces.CountAsync(s => s.CountryId == iran.Id), Is.EqualTo(1));
        var city = await DbContext.Cities.SingleAsync(c => c.StateProvinceId == province.Id);
        Assert.That(city.Published, Is.True);
        Assert.That(city.Name, Is.EqualTo("تهران"));
    }

    [Test]
    public async Task Existing_duplicate_countries_do_not_create_another_tehran()
    {
        var iran = new Country { Name = "Iran", TwoLetterIsoCode = "IR" };
        var duplicate = new Country { Name = "Iran duplicate", TwoLetterIsoCode = "ir" };
        DbContext.Countries.AddRange(iran, duplicate);
        await DbContext.SaveChangesAsync();
        var province = new StateProvince { CountryId = duplicate.Id, Name = "TEHRAN" };
        DbContext.StateProvinces.Add(province);
        await DbContext.SaveChangesAsync();
        DbContext.Cities.Add(new City { StateProvinceId = province.Id, Name = "TEHRAN" });
        await DbContext.SaveChangesAsync();

        await IranGeographySeed.SeedAsync(DbContext, CancellationToken.None);
        await IranGeographySeed.SeedAsync(DbContext, CancellationToken.None);

        Assert.That(await DbContext.Countries.CountAsync(x => x.TwoLetterIsoCode.ToUpper() == "IR"), Is.EqualTo(2));
        Assert.That(await DbContext.StateProvinces.CountAsync(x => x.CountryId == iran.Id), Is.Zero);
        Assert.That(await DbContext.Cities.CountAsync(x => x.StateProvinceId == province.Id), Is.EqualTo(1));
    }
}
