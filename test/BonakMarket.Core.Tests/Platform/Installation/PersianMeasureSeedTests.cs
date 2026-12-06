using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using BonakMarket.Core.Common.Configuration;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Installation.Seeding;
using BonakMarket.IO;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
[NonParallelizable]
[Category("Seeding")]
public class PersianMeasureSeedTests
{
    [Test]
    public async Task Persian_installation_uses_consistent_metric_units()
    {
        var culture = SeedDataSource.DiscoverCultures(new LocalFileSystem(SeedingHarness.SeedSourceDir))
            .Single(x => x.Culture == "fa-IR");

        using var harness = await SeedingHarness.SeedAsync(culture, seedSampleData: true);
        var db = harness.Db;
        var dimensions = db.MeasureDimensions.ToDictionary(x => x.SystemKeyword);
        var weights = db.MeasureWeights.ToDictionary(x => x.SystemKeyword);
        var settings = new MeasureSettings
        {
            BaseDimensionId = int.Parse(db.Settings.Single(x => x.StoreId == 0 && x.Name.ToLower() == "measuresettings.basedimensionid").Value),
            BaseWeightId = int.Parse(db.Settings.Single(x => x.StoreId == 0 && x.Name.ToLower() == "measuresettings.baseweightid").Value)
        };
        var service = new MeasureService(db, settings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.BaseDimensionId, Is.EqualTo(dimensions["cm"].Id));
            Assert.That(settings.BaseWeightId, Is.EqualTo(weights["kg"].Id));
            Assert.That(dimensions["cm"].Ratio, Is.EqualTo(1m));
            Assert.That(weights["kg"].Ratio, Is.EqualTo(1m));
            Assert.That(await service.ConvertDimensionAsync(1, dimensions["inch"], dimensions["cm"]), Is.EqualTo(2.54m));
            Assert.That(await service.ConvertDimensionAsync(1, dimensions["m"], dimensions["cm"]), Is.EqualTo(100m));
            Assert.That(await service.ConvertWeightAsync(1, weights["kg"], weights["g"]), Is.EqualTo(1000m));
            Assert.That(await service.ConvertWeightAsync(1, weights["lb"], weights["kg"]), Is.EqualTo(0.45m));
            Assert.That(db.Products.Single(x => x.Sku == "GF-1001").Weight, Is.EqualTo(0.1497m).Within(0.0001m));
            Assert.That(db.Products.Single(x => x.Sku == "FN-1001").Weight, Is.EqualTo(14.9685m).Within(0.0001m));
        }
    }
}
