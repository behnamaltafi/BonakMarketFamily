using System;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using BonakMarket.Core.Installation.Seeding;
using BonakMarket.IO;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
[NonParallelizable]
[Category("Seeding")]
public class PersianRegionalSeedTests
{
    [Test]
    public async Task Persian_installation_uses_Iranian_regional_defaults()
    {
        var culture = SeedDataSource.DiscoverCultures(new LocalFileSystem(SeedingHarness.SeedSourceDir))
            .Single(x => x.Culture == "fa-IR");

        using var harness = await SeedingHarness.SeedAsync(culture, seedSampleData: false);
        var db = harness.Db;
        var iran = db.Countries.Single(x => x.TwoLetterIsoCode == "IR");
        var zone = db.Settings.Single(x => x.StoreId == 0 && x.Name.ToLower() == "datetimesettings.defaultstoretimezoneid");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(db.Languages.Single(x => x.LanguageCulture == "fa-IR").Rtl, Is.True);
            Assert.That(iran.Name, Is.EqualTo("ایران"));
            Assert.That(iran.DisplayOrder, Is.EqualTo(1));
            Assert.That(iran.DiallingCode, Is.EqualTo(98));
            Assert.That(iran.Published && iran.AllowsBilling && iran.AllowsShipping, Is.True);
            Assert.That(zone.Value, Is.EqualTo("Asia/Tehran"));
            Assert.That(TimeZoneInfo.FindSystemTimeZoneById(zone.Value).BaseUtcOffset, Is.EqualTo(TimeSpan.FromMinutes(210)));
        }
    }
}
