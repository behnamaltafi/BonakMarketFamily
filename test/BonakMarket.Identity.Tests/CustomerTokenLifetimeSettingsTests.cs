using System.ComponentModel.DataAnnotations;
using BonakMarket.Identity.Configuration;
using BonakMarket.Identity.Models;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Platform.Identity;

[TestFixture]
public class CustomerTokenLifetimeSettingsTests
{
    [Test]
    public void DefaultsPreserveExistingLifetimes()
    {
        var settings = new CustomerIdentitySettings();
        Assert.That(settings.EffectiveAccessTokenLifetimeMinutes(), Is.EqualTo(10));
        Assert.That(settings.EffectiveRefreshTokenLifetimeDays(), Is.EqualTo(30));
    }

    [TestCase(0, 0, 1, 1)]
    [TestCase(25, 45, 25, 45)]
    [TestCase(61, 91, 60, 90)]
    public void PersistedValuesAreBounded(int access, int refresh, int expectedAccess, int expectedRefresh)
    {
        var settings = new CustomerIdentitySettings
        {
            AccessTokenLifetimeMinutes = access,
            RefreshTokenLifetimeDays = refresh
        };
        Assert.That(settings.EffectiveAccessTokenLifetimeMinutes(), Is.EqualTo(expectedAccess));
        Assert.That(settings.EffectiveRefreshTokenLifetimeDays(), Is.EqualTo(expectedRefresh));
    }

    [TestCase(1, 1, true)]
    [TestCase(60, 90, true)]
    [TestCase(0, 30, false)]
    [TestCase(61, 30, false)]
    [TestCase(10, 0, false)]
    [TestCase(10, 91, false)]
    public void AdminValidatesBothLifetimes(int access, int refresh, bool valid)
    {
        var model = new IdentityConfigurationModel
        {
            AccessTokenLifetimeMinutes = access,
            RefreshTokenLifetimeDays = refresh
        };
        var results = new System.Collections.Generic.List<ValidationResult>();
        Assert.That(Validator.TryValidateObject(model, new ValidationContext(model), results, true), Is.EqualTo(valid));
    }
}
