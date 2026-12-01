using System.IO;
using System.Linq;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Installation;
using BonakMarket.Core.Localization;
using BonakMarket.Engine;
using BonakMarket.IO;

namespace BonakMarket.Core.Tests.Platform.Installation;

/// <summary>
/// Reads the installer and app languages from the real "App_Data/Seed" folder.
/// </summary>
[TestFixture]
public class InstallationServiceLanguageTests
{
    private static InstallationService CreateService()
    {
        var appDataDir = Path.Combine(SeedingHarness.RepositoryRoot, "src", "BonakMarket.Web", "App_Data");

        var appContext = new Mock<IApplicationContext>();
        appContext.SetupGet(x => x.AppDataRoot).Returns(new LocalFileSystem(appDataDir));

        return new InstallationService(null, null, appContext.Object, null, null);
    }

    [Test]
    public void Installation_languages_come_from_culture_folders()
    {
        var languages = CreateService().GetInstallationLanguages();

        Assert.That(languages.Select(x => x.Code), Is.SupersetOf(new[] { "fa", "en" }));
        Assert.That(languages.Any(x => CultureHelper.IsGermanCulture(x.Code)), Is.False);

        var en = languages.Single(x => x.Code == "en");
        Assert.That(en.IsDefault, Is.False);
        Assert.That(en.Resources["AdminEmail"].Value, Is.EqualTo("Admin user email"));

        var fa = languages.Single(x => x.Code == "fa");
        Assert.That(fa.IsDefault, Is.True);
        Assert.That(fa.IsRightToLeft, Is.True);
        Assert.That(languages.Count(x => x.IsDefault), Is.EqualTo(1));
    }

    [Test]
    public void App_languages_come_from_culture_files()
    {
        var service = CreateService();

        Assert.That(service.GetAppLanguages().Select(x => x.Culture), Is.SupersetOf(new[] { "fa-IR", "en-US" }));
        Assert.That(service.GetAppLanguage("fa-ir").UniqueSeoCode, Is.EqualTo("fa"));
        Assert.That(service.GetAppLanguage("de-de"), Is.Null);
        Assert.That(service.GetAppLanguage("de-AT"), Is.Null);
        Assert.That(service.GetAppLanguage("fr-FR"), Is.Null);
    }

    [Test]
    public void Persian_is_the_default_even_with_an_English_host_culture()
    {
        using var culture = CultureHelper.Use("en-US");
        Assert.That(CreateService().GetCurrentLanguage().Code, Is.EqualTo("fa"));
    }

    [TestCase("de", true)]
    [TestCase("de-DE", true)]
    [TestCase("DE-at", true)]
    [TestCase("de-CH", true)]
    [TestCase("fa-IR", false)]
    [TestCase("en-US", false)]
    [TestCase(null, false)]
    public void German_culture_family_is_detected(string code, bool expected)
    {
        Assert.That(CultureHelper.IsGermanCulture(code), Is.EqualTo(expected));
    }
}
