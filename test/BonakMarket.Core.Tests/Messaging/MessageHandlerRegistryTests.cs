using System;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;
using BonakMarket.Messaging.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Messaging;

[TestFixture]
public sealed class MessageHandlerRegistryTests
{
    [Test]
    public void ResolvesIndependentConsumersForExactVersion()
    {
        var registry = new MessageHandlerRegistry(new[]
        {
            new MessageHandlerRegistration("test.message", 1, "b"),
            new MessageHandlerRegistration("test.message", 1, "a"),
            new MessageHandlerRegistration("test.message", 2, "c")
        });

        Assert.That(registry.ResolveConsumers(CreateEnvelope()), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(registry.ResolveConsumers(CreateEnvelope() with { MessageVersion = 2 }),
            Is.EqualTo(new[] { "c" }));
        Assert.That(registry.Resolve(CreateEnvelope(), "a").ConsumerName, Is.EqualTo("a"));
    }

    [Test]
    public void RejectsUnknownVersionAndConsumer()
    {
        var registry = new MessageHandlerRegistry(new[]
        {
            new MessageHandlerRegistration("test.message", 1, "a")
        });

        var versionError = Assert.Throws<MessageRoutingException>(() =>
            registry.ResolveConsumers(CreateEnvelope() with { MessageVersion = 3 }));
        Assert.That(versionError.Code, Is.EqualTo("message_subscription_not_found"));
        Assert.Throws<MessageRoutingException>(() => registry.Resolve(CreateEnvelope(), "missing"));
    }

    [Test]
    public void RejectsDuplicateRegistration()
    {
        var services = new ServiceCollection();
        services.AddMessageHandler<string, RecordingMessageHandler>("test.message", 1, "a");
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMessageHandler<string, RecordingMessageHandler>("test.message", 1, "a"));
    }

    [TestCase("ERP")]
    [TestCase("erp sync")]
    [TestCase("erp/customer")]
    public void RejectsNonCanonicalConsumerName(string consumer)
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentException>(() =>
            services.AddMessageHandler<string, RecordingMessageHandler>("test.message", 1, consumer));
    }

    [Test]
    public async Task InvokesOnlyRegisteredVersionInCurrentScope()
    {
        var services = new ServiceCollection();
        services.AddMessageHandler<string, RecordingMessageHandler>("test.message", 1, "a");
        services.AddSingleton<MessageHandlerRegistry>();
        services.AddScoped<InboxHandlerExecutor>();

        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        var executor = scope.ServiceProvider.GetRequiredService<InboxHandlerExecutor>();
        var recorder = scope.ServiceProvider.GetRequiredService<RecordingMessageHandler>();
        await executor.InvokeAsync(CreateInbox(), CancellationToken.None);

        Assert.That(recorder.Messages, Is.EqualTo(new[] { "hello" }));

        using var otherScope = provider.CreateScope();
        Assert.That(otherScope.ServiceProvider.GetRequiredService<RecordingMessageHandler>().Messages, Is.Empty);
    }

    [Test]
    public void RejectsNullDeserializedPayload()
    {
        var handler = new RecordingMessageHandler();
        var invoker = new MessageHandlerInvoker<string>(handler);
        Assert.ThrowsAsync<JsonException>(async () =>
            await invoker.InvokeAsync(CreateEnvelope() with { Payload = "null" }, CancellationToken.None));
        Assert.That(handler.Messages, Is.Empty);
    }

    [Test]
    public void RejectsCancelledInvocation()
    {
        var handler = new RecordingMessageHandler();
        var invoker = new MessageHandlerInvoker<string>(handler);
        Assert.CatchAsync<OperationCanceledException>(async () =>
            await invoker.InvokeAsync(CreateEnvelope(), new CancellationToken(true)));
        Assert.That(handler.Messages, Is.Empty);
    }

    private static MessageEnvelope CreateEnvelope() => new()
    {
        MessageId = Guid.NewGuid(),
        MessageType = "test.message",
        Payload = "\"hello\"",
        Source = "tests"
    };

    private static InboxMessage CreateInbox() => new()
    {
        MessageId = Guid.NewGuid(),
        MessageType = "test.message",
        MessageVersion = 1,
        Payload = "\"hello\"",
        Source = "tests",
        ConsumerName = "a",
        MaxAttempts = 10,
        AvailableOnUtc = DateTime.UtcNow
    };
}
