using NUnit.Framework;
using BonakMarket.Core.Localization;
using BonakMarket.ERP.Services;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpErrorMessagesTests
{
    [Test]
    public void Known_code_uses_native_localization()
    {
        Localizer localize = (key, args) => new LocalizedString(key);
        Assert.That(ErpErrorMessages.Describe(localize, "connection_disabled"),
            Is.EqualTo("Plugins.ERP.Errors.connection_disabled"));
    }

    [TestCase("future_error")]
    [TestCase("Raw provider text with credential")]
    public void Unknown_error_uses_safe_fallback(string code)
    {
        Localizer localize = (key, args) => new LocalizedString(key, key != "Plugins.ERP.Errors.operation_failed");
        Assert.That(ErpErrorMessages.Describe(localize, code),
            Is.EqualTo("Plugins.ERP.Errors.operation_failed"));
    }

    [Test]
    public void Empty_error_remains_empty()
    {
        Assert.That(ErpErrorMessages.Describe(NullLocalizer.Instance, null), Is.Empty);
    }
}
