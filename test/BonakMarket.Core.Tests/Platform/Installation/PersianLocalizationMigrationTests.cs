using System;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Installation.Seeding;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Migrations;
using BonakMarket.Engine.Modularity;
using BonakMarket.IO;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
[NonParallelizable]
[Category("Seeding")]
public class PersianLocalizationMigrationTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task Upgrade_preserves_existing_data_and_is_repeatable(bool hasNeutralPersian)
    {
        var culture = SeedDataSource.DiscoverCultures(new LocalFileSystem(SeedingHarness.SeedSourceDir))
            .Single(x => x.Culture == "en-US");
        using var harness = await SeedingHarness.SeedAsync(culture, seedSampleData: true);
        var db = harness.Db;
        Language existingPersian = null;
        if (hasNeutralPersian)
        {
            existingPersian = new Language { Name = "Persian", LanguageCulture = "fa", UniqueSeoCode = "fa", Published = true };
            db.Languages.Add(existingPersian);
        }
        var german = new Language
        {
            Name = "Deutsch",
            LanguageCulture = "de-DE",
            UniqueSeoCode = "de",
            Published = true
        };
        db.Languages.Add(german);
        await db.SaveChangesAsync();
        var currencyIds = db.Currencies.Select(x => x.Id).OrderBy(x => x).ToArray();
        var productPrices = db.Products.OrderBy(x => x.Id).Select(x => x.Price).ToArray();
        var productWeights = db.Products.OrderBy(x => x.Id).Select(x => x.Weight).ToArray();
        var catalog = new Mock<IModuleCatalog>();
        catalog.SetupGet(x => x.Modules).Returns(Array.Empty<IModuleDescriptor>());
        var migration = new PersianLocalizationMigration(harness.AppContext, catalog.Object);

        await migration.SeedAsync(db);
        var persian = db.Languages.Single(x => x.LanguageCulture == "fa-IR");
        var resourceCount = db.LocaleStringResources.Count(x => x.LanguageId == persian.Id);
        var resource = db.LocaleStringResources.First(x => x.LanguageId == persian.Id);
        db.ChangeTracker.AutoDetectChangesEnabled = true;
        resource.ResourceValue = "ترجمه سفارشی";
        resource.IsTouched = true;
        await db.SaveChangesAsync();

        await migration.SeedAsync(db);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(db.Languages.Count(x => x.LanguageCulture == "fa-IR"), Is.EqualTo(1));
            if (existingPersian != null)
            {
                Assert.That(persian.Id, Is.EqualTo(existingPersian.Id));
            }
            Assert.That(db.Languages.Count(x => x.UniqueSeoCode == "fa"), Is.EqualTo(1));
            Assert.That(persian.Published && persian.Rtl, Is.True);
            Assert.That(german.Published, Is.False);
            Assert.That(db.Languages.Any(x => x.LanguageCulture == "en-US" && x.Published), Is.True);
            Assert.That(resourceCount, Is.GreaterThan(1000));
            Assert.That(db.LocaleStringResources.Count(x => x.LanguageId == persian.Id), Is.EqualTo(resourceCount));
            Assert.That(db.LocaleStringResources.Where(x => x.LanguageId == persian.Id).Select(x => x.ResourceName).ToList()
                .GroupBy(x => x, StringComparer.OrdinalIgnoreCase).All(x => x.Count() == 1), Is.True);
            Assert.That(resource.ResourceValue, Is.EqualTo("ترجمه سفارشی"));
            Assert.That(db.Settings.Single(x => x.StoreId == 0 && x.Name.ToLower() == "localizationsettings.defaultadminlanguageid").Value, Is.EqualTo(persian.Id.ToString()));
            Assert.That(db.Currencies.Select(x => x.Id).OrderBy(x => x).ToArray(), Is.EqualTo(currencyIds));
            Assert.That(db.Products.OrderBy(x => x.Id).Select(x => x.Price).ToArray(), Is.EqualTo(productPrices));
            Assert.That(db.Products.OrderBy(x => x.Id).Select(x => x.Weight).ToArray(), Is.EqualTo(productWeights));
        }
    }
    [Test]
    public async Task Upgrade_rejects_ambiguous_language_records_without_creating_more()
    {
        var culture = SeedDataSource.DiscoverCultures(new LocalFileSystem(SeedingHarness.SeedSourceDir))
            .Single(x => x.Culture == "en-US");
        using var harness = await SeedingHarness.SeedAsync(culture, seedSampleData: false);
        var db = harness.Db;
        db.Languages.AddRange(
            new Language { Name = "Persian", LanguageCulture = "fa", UniqueSeoCode = "fa", Published = true },
            new Language { Name = "Persian Iran", LanguageCulture = "fa-IR", UniqueSeoCode = "ir", Published = true });
        await db.SaveChangesAsync();

        var count = db.Languages.Count();
        var catalog = new Mock<IModuleCatalog>();
        catalog.SetupGet(x => x.Modules).Returns(Array.Empty<IModuleDescriptor>());
        var migration = new PersianLocalizationMigration(harness.AppContext, catalog.Object);

        Assert.ThrowsAsync<InvalidOperationException>(() => migration.SeedAsync(db));

        db.ChangeTracker.Clear();
        Assert.That(db.Languages.Count(), Is.EqualTo(count));
        Assert.That(db.Languages.Count(x => x.LanguageCulture == "fa" || x.LanguageCulture == "fa-IR"), Is.EqualTo(2));
    }

    [Test]
    public async Task Failed_module_import_rolls_back_language_and_resources()
    {
        var culture = SeedDataSource.DiscoverCultures(new LocalFileSystem(SeedingHarness.SeedSourceDir))
            .Single(x => x.Culture == "en-US");
        using var harness = await SeedingHarness.SeedAsync(culture, seedSampleData: false);
        var db = harness.Db;
        var languageCount = db.Languages.Count();
        var resourceCount = db.LocaleStringResources.Count();
        var catalog = new Mock<IModuleCatalog>();
        catalog.SetupGet(x => x.Modules).Throws(new InvalidOperationException("Simulated module import failure."));
        var migration = new PersianLocalizationMigration(harness.AppContext, catalog.Object);

        Assert.ThrowsAsync<InvalidOperationException>(() => migration.SeedAsync(db));

        db.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(db.Languages.Count(), Is.EqualTo(languageCount));
            Assert.That(db.LocaleStringResources.Count(), Is.EqualTo(resourceCount));
            Assert.That(db.Languages.Any(x => x.LanguageCulture == "fa-IR"), Is.False);
        }
    }
}
