using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Platform.Installation;

[TestFixture]
public class PersianEmailTemplateTests
{
    [Test]
    public void Persian_templates_preserve_native_Liquid_tokens_and_metadata()
    {
        var root = Path.Combine(SeedingHarness.RepositoryRoot, "src", "BonakMarket.Web", "App_Data", "EmailTemplates");
        var englishFiles = Directory.GetFiles(Path.Combine(root, "en"), "*.xml").Select(Path.GetFileName).ToArray();
        var persianFiles = Directory.GetFiles(Path.Combine(root, "fa"), "*.xml").Select(Path.GetFileName).ToArray();

        Assert.That(englishFiles, Is.Not.Empty);
        Assert.That(persianFiles, Is.EquivalentTo(englishFiles));

        foreach (var name in englishFiles)
        {
            var english = XDocument.Load(Path.Combine(root, "en", name)).Root;
            var persian = XDocument.Load(Path.Combine(root, "fa", name)).Root;

            foreach (var field in new[] { "To", "ReplyTo", "ModelTypes" })
            {
                Assert.That((string)persian.Element(field), Is.EqualTo((string)english.Element(field)), $"{name}: {field}");
            }

            Assert.That(GetLiquidTokens(persian.Value), Is.EquivalentTo(GetLiquidTokens(english.Value)), name);
        }
    }

    private static string[] GetLiquidTokens(string value)
        => Regex.Matches(value, @"\{\{[\s\S]*?\}\}|\{%[\s\S]*?%\}")
            .Select(x => x.Value).ToArray();
}
