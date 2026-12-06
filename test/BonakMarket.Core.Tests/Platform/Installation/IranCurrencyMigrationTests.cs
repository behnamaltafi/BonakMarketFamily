using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using BonakMarket.Core.Common;
using BonakMarket.Core.Installation.Seeding;
using BonakMarket.Core.Migrations;
using BonakMarket.IO;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
[NonParallelizable]
[Category("Seeding")]
public class IranCurrencyMigrationTests
{
    [Test]
    public async Task Existing_non_rial_installation_is_not_reconfigured()
    {
        using var harness = await SeedEnglishAsync();
        var db = harness.Db;
        var store = await db.Stores.SingleAsync();
        var originalDefault = store.DefaultCurrencyId;
        var originalSettings = await db.Settings.Where(x => x.StoreId == 0).ToDictionaryAsync(x => x.Name, x => x.Value);

        await new IranCurrencyMigration().SeedAsync(db);

        Assert.That(await db.Currencies.AnyAsync(x => x.CurrencyCode == "IRT"), Is.False);
        Assert.That(store.DefaultCurrencyId, Is.EqualTo(originalDefault));
        Assert.That(await db.Settings.Where(x => x.StoreId == 0).ToDictionaryAsync(x => x.Name, x => x.Value),
            Is.EquivalentTo(originalSettings));
    }

    [Test]
    public async Task Rial_installation_provisions_hidden_toman_once_without_overwriting_preferences()
    {
        using var harness = await SeedEnglishAsync();
        var db = harness.Db;
        var rial = new Currency
        {
            Name = "Iranian rial",
            CurrencyCode = "IRR",
            Rate = 1m,
            Published = true,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        };
        db.Currencies.Add(rial);
        await db.SaveChangesAsync();

        var settings = await db.Settings.Where(x => x.StoreId == 0).ToListAsync();
        settings.Single(x => string.Equals(x.Name, "CurrencySettings.PrimaryCurrencyId",
            StringComparison.OrdinalIgnoreCase)).Value = rial.Id.ToString();
        settings.Single(x => string.Equals(x.Name, "CurrencySettings.PrimaryExchangeCurrencyId",
            StringComparison.OrdinalIgnoreCase)).Value = rial.Id.ToString();
        var store = await db.Stores.SingleAsync();
        store.DefaultCurrencyId = rial.Id;
        store.PrimaryExchangeRateCurrencyId = rial.Id;
        await db.SaveChangesAsync();

        var migration = new IranCurrencyMigration();
        await migration.SeedAsync(db);
        await migration.SeedAsync(db);

        var toman = await db.Currencies.SingleAsync(x => x.CurrencyCode == "IRT");
        Assert.That(toman.Rate, Is.EqualTo(0.1m));
        Assert.That(toman.Published, Is.False);
        Assert.That(store.DefaultCurrencyId, Is.EqualTo(rial.Id));

        toman.Name = "Existing custom toman";
        await db.SaveChangesAsync();
        await migration.SeedAsync(db);
        Assert.That(await db.Currencies.CountAsync(x => x.CurrencyCode == "IRT"), Is.EqualTo(1));
        Assert.That(toman.Name, Is.EqualTo("Existing custom toman"));
    }

    private static Task<SeedingHarness> SeedEnglishAsync()
    {
        var culture = SeedDataSource.DiscoverCultures(new LocalFileSystem(SeedingHarness.SeedSourceDir))
            .Single(x => x.Culture == "en-US");
        return SeedingHarness.SeedAsync(culture, seedSampleData: false);
    }
}
