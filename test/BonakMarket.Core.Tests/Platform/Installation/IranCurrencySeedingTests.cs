using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using BonakMarket.Core.Common;
using BonakMarket.Core.Installation.Seeding;
using BonakMarket.IO;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
[NonParallelizable]
[Category("Seeding")]
public class IranCurrencySeedingTests
{
    [Test]
    public async Task Persian_installation_uses_rial_base_and_toman_display()
    {
        var culture = SeedDataSource.DiscoverCultures(new LocalFileSystem(SeedingHarness.SeedSourceDir))
            .Single(x => x.Culture == "fa-IR");
        using var harness = await SeedingHarness.SeedAsync(culture, seedSampleData: false);
        var db = harness.Db;
        var rial = await db.Currencies.SingleAsync(x => x.CurrencyCode == "IRR");
        var toman = await db.Currencies.SingleAsync(x => x.CurrencyCode == "IRT");
        var store = await db.Stores.SingleAsync();
        var settings = await db.Settings.Where(x => x.StoreId == 0).ToListAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rial.Rate, Is.EqualTo(1m));
            Assert.That(toman.Rate, Is.EqualTo(0.1m));
            Assert.That(rial.RoundNumDecimals, Is.Zero);
            Assert.That(toman.RoundNumDecimals, Is.EqualTo(1));
            Assert.That(rial.Published, Is.False);
            Assert.That(toman.Published, Is.True);
            Assert.That(await db.Currencies.CountAsync(x => x.Published), Is.EqualTo(1));
            Assert.That(store.DefaultCurrencyId, Is.EqualTo(toman.Id));
            Assert.That(store.PrimaryExchangeRateCurrencyId, Is.EqualTo(rial.Id));
            Assert.That(int.Parse(settings.Single(x => string.Equals(x.Name,
                "CurrencySettings.PrimaryCurrencyId", StringComparison.OrdinalIgnoreCase)).Value), Is.EqualTo(rial.Id));
            Assert.That(int.Parse(settings.Single(x => string.Equals(x.Name,
                "CurrencySettings.PrimaryExchangeCurrencyId", StringComparison.OrdinalIgnoreCase)).Value), Is.EqualTo(rial.Id));
            Assert.That(bool.Parse(settings.Single(x => string.Equals(x.Name,
                "CurrencySettings.AutoUpdateEnabled", StringComparison.OrdinalIgnoreCase)).Value), Is.False);
            Assert.That(new Money(1500001m, rial).ExchangeTo(toman, rial).Amount, Is.EqualTo(150000.1m));
            Assert.That(new Money(150000.1m, toman).ExchangeTo(rial, rial).Amount, Is.EqualTo(1500001m));
        }
    }
}
