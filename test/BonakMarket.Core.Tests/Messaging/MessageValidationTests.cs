using System;
using System.Text.Json;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Messaging;

[TestFixture]
public sealed class MessageValidationTests
{
    [Test]
    public void AcceptsValidEnvelope()
    {
        Assert.DoesNotThrow(() => MessageValidation.Validate(CreateMessage(), "local"));
    }

    [Test]
    public void RejectsEmptyMessageId()
    {
        Assert.Throws<ArgumentException>(() =>
            MessageValidation.Validate(CreateMessage() with { MessageId = Guid.Empty }, "local"));
    }

    [TestCase(0, 10)]
    [TestCase(1, 0)]
    [TestCase(1, 101)]
    public void RejectsInvalidVersionOrRetryLimit(int version, int attempts)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MessageValidation.Validate(CreateMessage() with
            {
                MessageVersion = version,
                MaxAttempts = attempts
            }, "local"));
    }

    [TestCase("")]
    [TestCase(" local")]
    [TestCase("local ")]
    public void RejectsInvalidRoute(string route)
    {
        Assert.Throws<ArgumentException>(() => MessageValidation.Validate(CreateMessage(), route));
    }

    [Test]
    public void RejectsOversizedUtf8Payload()
    {
        string payload = "\"" + new string('é', MessageValidation.MaxPayloadBytes / 2) + "\"";
        Assert.Throws<ArgumentException>(() =>
            MessageValidation.Validate(CreateMessage() with { Payload = payload }, "local"));
    }

    [Test]
    public void RejectsNonObjectHeaders()
    {
        Assert.Throws<ArgumentException>(() =>
            MessageValidation.Validate(CreateMessage() with { Headers = "[]" }, "local"));
    }

    [Test]
    public void RejectsMalformedPayload()
    {
        Assert.Catch<JsonException>(() =>
            MessageValidation.Validate(CreateMessage() with { Payload = "{" }, "local"));
    }

    [Test]
    public void RejectsNonUtcSchedule()
    {
        Assert.Throws<ArgumentException>(() =>
            MessageValidation.Validate(CreateMessage() with
            {
                AvailableOnUtc = new DateTime(2026, 12, 2)
            }, "local"));
    }

    [Test]
    public void AcceptsUtcScheduleAndOptionalStore()
    {
        Assert.DoesNotThrow(() => MessageValidation.Validate(CreateMessage() with
        {
            AvailableOnUtc = DateTime.UtcNow.AddMinutes(1),
            StoreId = null,
            Headers = "{}"
        }, "local"));
    }

    [Test]
    public void RejectsInvalidStore()
    {
        Assert.Throws<ArgumentException>(() =>
            MessageValidation.Validate(CreateMessage() with { StoreId = 0 }, "local"));
    }

    [TestCase("Authorization")]
    [TestCase("proxy-authorization")]
    [TestCase("Set-Cookie")]
    [TestCase("X-API-Key")]
    [TestCase("access_token")]
    [TestCase("ClientSecret")]
    [TestCase("OTP")]
    public void RejectsCredentialHeaderNames(string name)
    {
        string headers = JsonSerializer.Serialize(new System.Collections.Generic.Dictionary<string, string>
        {
            [name] = "sample"
        });
        Assert.Throws<ArgumentException>(() =>
            MessageValidation.Validate(CreateMessage() with { Headers = headers }, "local"));
    }

    [Test]
    public void AcceptsNonCredentialMetadataHeaders()
    {
        Assert.DoesNotThrow(() => MessageValidation.Validate(CreateMessage() with
        {
            Headers = "{\"traceparent\":\"sample\",\"schema\":\"v1\"}"
        }, "local"));
    }

    private static MessageEnvelope CreateMessage()
    {
        return new MessageEnvelope
        {
            MessageId = Guid.NewGuid(),
            MessageType = "test.message",
            Payload = "{}",
            Source = "tests"
        };
    }
}
