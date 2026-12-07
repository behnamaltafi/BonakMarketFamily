using BonakMarket.Messaging.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Messaging;

[TestFixture]
public sealed class MessageContentFingerprintTests
{
    [Test]
    public void FingerprintIsStableAndDistinguishesPayloadAndHeaders()
    {
        string fingerprint = MessageContentFingerprint.Compute("{\"id\":1}", "{}");
        Assert.That(fingerprint, Has.Length.EqualTo(64));
        Assert.That(MessageContentFingerprint.Compute("{\"id\":1}", "{}"), Is.EqualTo(fingerprint));
        Assert.That(MessageContentFingerprint.Compute("{\"id\":2}", "{}"), Is.Not.EqualTo(fingerprint));
        Assert.That(MessageContentFingerprint.Compute("{\"id\":1}", null), Is.Not.EqualTo(fingerprint));
        Assert.That(MessageContentFingerprint.Compute("{ \"id\":1}", "{}"), Is.Not.EqualTo(fingerprint));
        Assert.That(MessageContentFingerprint.Compute("{}", ""), Is.Not.EqualTo(MessageContentFingerprint.Compute("{}", null)));
    }
}
