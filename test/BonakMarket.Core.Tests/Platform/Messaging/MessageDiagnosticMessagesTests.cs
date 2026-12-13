using NUnit.Framework;
using BonakMarket.Core.Localization;
using BonakMarket.Messaging.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class MessageDiagnosticMessagesTests
{
    [Test]
    public void Known_error_resolves_existing_resource()
    {
        Assert.That(MessageDiagnosticMessages.Error(NullLocalizer.Instance, "lease_expired"),
            Is.EqualTo("Plugins.Messaging.Errors.lease_expired"));
    }

    [Test]
    public void Unknown_diagnostic_does_not_echo_provider_text()
    {
        Assert.That(MessageDiagnosticMessages.Error(NullLocalizer.Instance, "provider secret"),
            Is.EqualTo("Plugins.Messaging.Errors.Unknown"));
    }
}
