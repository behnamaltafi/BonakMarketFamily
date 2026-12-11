using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
public class ModuleLocalizationTests
{
    [Test]
    public void Persian_module_resources_match_english_keys_and_format_items()
    {
        var root = Path.Combine(SeedingHarness.RepositoryRoot, "src", "BonakMarket.Modules");
        var englishFiles = Directory.GetFiles(root, "resources.en-us.xml", SearchOption.AllDirectories)
            .Where(x => Path.GetFileName(Path.GetDirectoryName(x)) == "Localization")
            .ToArray();

        Assert.That(englishFiles, Is.Not.Empty);

        foreach (var englishFile in englishFiles)
        {
            var persianFile = Path.Combine(Path.GetDirectoryName(englishFile), "resources.fa-ir.xml");
            Assert.That(File.Exists(persianFile), Is.True, persianFile);

            var english = XDocument.Load(englishFile);
            var persian = XDocument.Load(persianFile);
            Assert.That((string)persian.Root.Attribute("IsRightToLeft"), Is.EqualTo("true").IgnoreCase, persianFile);

            var enResources = english.Descendants("LocaleResource").ToDictionary(GetResourcePath);
            var faResources = persian.Descendants("LocaleResource").ToDictionary(GetResourcePath);
            Assert.That(enResources.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(enResources.Count));
            Assert.That(faResources.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(faResources.Count));
            Assert.That(faResources.Keys, Is.EquivalentTo(enResources.Keys), persianFile);

            foreach (var (key, resource) in enResources)
            {
                var translated = faResources[key];
                Assert.That((string)translated.Attribute("AppendRootKey"),
                    Is.EqualTo((string)resource.Attribute("AppendRootKey")), $"{persianFile}: {key}");

                var enValue = resource.Element("Value");
                var faValue = translated.Element("Value");
                Assert.That(faValue != null, Is.EqualTo(enValue != null), $"{persianFile}: {key}");

                if (enValue != null)
                {
                    Assert.That(GetFormatItems(faValue.Value), Is.EquivalentTo(GetFormatItems(enValue.Value)),
                        $"{persianFile}: {key}");
                }
            }
        }
    }

    private static string GetResourcePath(XElement element)
        => string.Join("/", element.AncestorsAndSelf("LocaleResource")
            .Reverse().Select(x => (string)x.Attribute("Name")));

    private static string[] GetFormatItems(string value)
        => Regex.Matches(value, @"\{\d+(?:[^}]*)\}").Select(x => x.Value).ToArray();
}
