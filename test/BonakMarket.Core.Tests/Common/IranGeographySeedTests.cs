using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using NUnit.Framework;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;

namespace BonakMarket.Core.Tests.Common;

[TestFixture]
public class IranGeographySeedTests : ServiceTestBase
{
    [Test]
    public async Task Repeated_seed_reuses_iran_and_tehran()
    {
        await using var db = CreateIsolatedDbContext();

        var iran = new Country
        {
            Name = "Iran", TwoLetterIsoCode = "IR", ThreeLetterIsoCode = "IRN",
            NumericIsoCode = 364, Published = true, AllowsBilling = true, AllowsShipping = true
        };
        db.Countries.Add(iran);
        await db.SaveChangesAsync();
        var province = new StateProvince { CountryId = iran.Id, Name = "Tehran", Published = true };
        db.StateProvinces.Add(province);
        await db.SaveChangesAsync();

        await IranGeographySeed.SeedAsync(db, CancellationToken.None);
        await IranGeographySeed.SeedAsync(db, CancellationToken.None);

        Assert.That(await db.Countries.CountAsync(c => c.TwoLetterIsoCode == "IR"), Is.EqualTo(1));
        Assert.That(await db.StateProvinces.CountAsync(s => s.CountryId == iran.Id), Is.EqualTo(1));
        var city = await db.Cities.SingleAsync(c => c.StateProvinceId == province.Id);
        Assert.That(city.Published, Is.True);
        Assert.That(city.Name, Is.EqualTo("تهران"));
    }

    [Test]
    public async Task Existing_duplicate_countries_do_not_create_another_tehran()
    {
        await using var db = CreateIsolatedDbContext();

        var iran = new Country { Name = "Iran", TwoLetterIsoCode = "IR" };
        var duplicate = new Country { Name = "Iran duplicate", TwoLetterIsoCode = "ir" };
        db.Countries.AddRange(iran, duplicate);
        await db.SaveChangesAsync();
        var province = new StateProvince { CountryId = duplicate.Id, Name = "TEHRAN" };
        db.StateProvinces.Add(province);
        await db.SaveChangesAsync();
        db.Cities.Add(new City { StateProvinceId = province.Id, Name = "TEHRAN" });
        await db.SaveChangesAsync();

        await IranGeographySeed.SeedAsync(db, CancellationToken.None);
        await IranGeographySeed.SeedAsync(db, CancellationToken.None);

        Assert.That(await db.Countries.CountAsync(x => x.TwoLetterIsoCode.ToUpper() == "IR"), Is.EqualTo(2));
        Assert.That(await db.StateProvinces.CountAsync(x => x.CountryId == iran.Id), Is.Zero);
        Assert.That(await db.Cities.CountAsync(x => x.StateProvinceId == province.Id), Is.EqualTo(1));
    }

    private SmartDbContext CreateIsolatedDbContext()
    {
        var fixtureOptions = DbContext.GetService<IDbContextOptions>();
        var options = new DbContextOptionsBuilder<SmartDbContext>((DbContextOptions<SmartDbContext>)fixtureOptions)
            .UseInMemoryDatabase(nameof(IranGeographySeedTests), new InMemoryDatabaseRoot())
            .Options;

        return new SmartDbContext(options);
    }
}
