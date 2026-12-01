using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using BonakMarket.Core.Data.Migrations;
using BonakMarket.Core.Installation.Seeding;
using BonakMarket.Core.Localization;
using BonakMarket.IO;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
[NonParallelizable]
[Category("Seeding")]
public class LocaleResourcesMigrationTests
{
    [Test]
    public async Task Case_insensitive_resource_and_culture_keys_reuse_existing_rows()
    {
        var culture = SeedDataSource.DiscoverCultures(new LocalFileSystem(SeedingHarness.SeedSourceDir))
            .Single(x => x.Culture == "fa-IR");
        using var harness = await SeedingHarness.SeedAsync(culture, seedSampleData: false);
        var db = harness.Db;
        var languageId = db.Languages.Single().Id;
        var resource = new LocaleStringResource
        {
            LanguageId = languageId,
            ResourceName = "audit.persian.case",
            ResourceValue = "Previous"
        };
        db.LocaleStringResources.Add(resource);
        await db.SaveChangesAsync();

        for (var i = 0; i < 2; i++)
        {
            await db.MigrateLocaleResourcesAsync(builder => builder.AddOrUpdate("Audit.Persian.Case")
                .Value("English").Value("fa-ir", "Persian"));
        }

        var rows = db.LocaleStringResources
            .Where(x => x.LanguageId == languageId && x.ResourceName.ToLower() == "audit.persian.case")
            .ToList();

        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].Id, Is.EqualTo(resource.Id));
        Assert.That(rows[0].ResourceValue, Is.EqualTo("Persian"));
    }
}
