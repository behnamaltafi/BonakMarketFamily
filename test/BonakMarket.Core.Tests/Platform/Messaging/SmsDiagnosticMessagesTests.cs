using NUnit.Framework;
using BonakMarket.Core.Localization;
using BonakMarket.MultiSms.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class SmsDiagnosticMessagesTests
{
    [Test]
    public void Numeric_diagnostics_and_known_reasons_are_localized()
    {
        Localizer localize = (key, args) => new LocalizedString(args.Length == 0 ? key : key + ": " + args[0]);
        var message = SmsDiagnosticMessages.Describe(localize, "ProviderRejected; HTTP=400; Code=12; InvalidMapping");
        Assert.That(message, Does.Contain("Diagnostic.ProviderRejected"));
        Assert.That(message, Does.Contain("Diagnostic.Http: 400"));
        Assert.That(message, Does.Contain("Diagnostic.Code: 12"));
        Assert.That(message, Does.Contain("Diagnostic.Reason.InvalidMapping"));
    }

    [Test]
    public void Unknown_segments_do_not_echo_arbitrary_text()
    {
        var message = SmsDiagnosticMessages.Describe(NullLocalizer.Instance, "unexpected; secret=token");
        Assert.That(message, Is.EqualTo("Plugins.Sms.MultiSms.Diagnostic.Unknown"));
    }
}
