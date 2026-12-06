using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using BonakMarket.Core.Common;
using BonakMarket.Core.Installation.Seeding;
using BonakMarket.IO;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
[NonParallelizable]
[Category("Seeding")]
public class PersianCurrencySeedTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task Persian_installation_uses_rial_accounting_and_toman_display(bool seedSampleData)
    {
        var culture = SeedDataSource.DiscoverCultures(new LocalFileSystem(SeedingHarness.SeedSourceDir))
            .Single(x => x.Culture == "fa-IR");

        using var harness = await SeedingHarness.SeedAsync(culture, seedSampleData);
        var db = harness.Db;
        var rial = db.Currencies.Single(x => x.CurrencyCode == "IRR");
        var toman = db.Currencies.Single(x => x.CurrencyCode == "IRT");
        var store = db.Stores.Single();
        var primary = db.Settings.Single(x => x.StoreId == 0 && x.Name.ToLower() == "currencysettings.primarycurrencyid");
        var exchange = db.Settings.Single(x => x.StoreId == 0 && x.Name.ToLower() == "currencysettings.primaryexchangecurrencyid");
        var money = new Money(12345.67m, rial);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rial.CurrencyCode, Is.EqualTo("IRR"));
            Assert.That(rial.Name, Is.EqualTo("ریال ایران"));
            Assert.That(rial.DisplayLocale, Is.EqualTo("fa-IR"));
            Assert.That(rial.Published, Is.False);
            Assert.That(toman.Published, Is.True);
            Assert.That(toman.Rate, Is.EqualTo(0.1m));
            Assert.That(toman.RoundNumDecimals, Is.EqualTo(1));
            Assert.That(rial.Rate, Is.EqualTo(1m));
            Assert.That(rial.RoundNumDecimals, Is.Zero);
            Assert.That(int.Parse(primary.Value), Is.EqualTo(rial.Id));
            Assert.That(int.Parse(exchange.Value), Is.EqualTo(rial.Id));
            Assert.That(store.DefaultCurrencyId, Is.EqualTo(toman.Id));
            Assert.That(store.PrimaryExchangeRateCurrencyId, Is.EqualTo(rial.Id));
            Assert.That(money.Amount, Is.EqualTo(12345.67m));
            Assert.That(money.RoundedAmount, Is.EqualTo(12346m));
            Assert.That(money.TruncatedAmount, Is.EqualTo(12345m));
            Assert.That(money.ExchangeTo(rial, rial).Amount, Is.EqualTo(money.Amount));
        }
    }

    [TestCase(0, 12.987, 12)]
    [TestCase(2, 12.987, 12.98)]
    [TestCase(2, -12.987, -12.98)]
    public void Money_truncates_using_decimal_places(int digits, double amount, double expected)
    {
        var money = new Money((decimal)amount, new Currency { RoundNumDecimals = digits });
        Assert.That(money.TruncatedAmount, Is.EqualTo((decimal)expected));
    }
}
