using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
public class CoreCatalogLocalizationTests
{
    [Test]
    public void Persian_catalog_matches_English_keys_and_format_items()
    {
        var root = Path.Combine(SeedingHarness.SeedSourceDir, "cultures");
        var english = XDocument.Load(Path.Combine(root, "en-US", "resources", "all.smres.xml"));
        var persian = XDocument.Load(Path.Combine(root, "fa-IR", "resources", "all.smres.xml"));

        var enResources = english.Descendants("LocaleResource")
            .ToDictionary(x => (string)x.Attribute("Name"), x => x.Element("Value").Value);
        var faResources = persian.Descendants("LocaleResource")
            .ToDictionary(x => (string)x.Attribute("Name"), x => x.Element("Value").Value);

        Assert.That(enResources.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(enResources.Count));
        Assert.That(faResources.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(faResources.Count));
        Assert.That(faResources.Keys, Is.EquivalentTo(enResources.Keys));

        foreach (var (key, value) in enResources)
        {
            Assert.That(GetFormatItems(faResources[key]), Is.EquivalentTo(GetFormatItems(value)), key);
        }
    }

    private static string[] GetFormatItems(string value)
        => Regex.Matches(value, @"\{\d+(?:[^}]*)\}").Select(x => x.Value).ToArray();
}
