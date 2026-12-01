using System.Linq;
using System.Text.RegularExpressions;
using BonakMarket.Core.Data.Migrations;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
public class CoreSeederLocalizationTests
{
    [Test]
    public void Active_core_seeder_has_Persian_values_for_all_English_resources()
    {
        var builder = new LocaleResourcesBuilder();
        new SmartDbContextDataSeeder().MigrateLocaleResources(builder);

        var entries = builder.Build().Where(x => x.Value != null).ToArray();
        Assert.That(entries, Is.Not.Empty);
        Assert.That(entries.Any(x => x.Lang == "de"), Is.False);

        var persian = entries.Where(x => x.Lang == "fa")
            .ToLookup(x => x.Key);

        foreach (var english in entries.Where(x => x.Lang == null || x.Lang == "en"))
        {
            var translations = persian[english.Key];
            Assert.That(translations, Is.Not.Empty, english.Key);
            Assert.That(translations.All(x => !string.IsNullOrWhiteSpace(x.Value)), Is.True, english.Key);

            foreach (var translation in translations)
            {
                Assert.That(GetFormatItems(translation.Value), Is.EquivalentTo(GetFormatItems(english.Value)),
                    english.Key);
            }
        }
    }

    private static string[] GetFormatItems(string value)
        => Regex.Matches(value, @"\{\d+(?:[^}]*)\}").Select(x => x.Value).ToArray();
}
