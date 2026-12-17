using System;
using System.Threading;
using System.Threading.Tasks;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;
using BonakMarket.Messaging.Services;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Messaging;

[TestFixture]
public sealed class AutofacMessageHandlerTests
{
    [Test]
    public async Task NativeContainerResolvesKeyedHandlerInCurrentLifetimeScope()
    {
        var services = new ServiceCollection();
        services.AddMessageHandler<string, RecordingMessageHandler>("test.message", 1, "a");
        services.AddSingleton<MessageHandlerRegistry>();
        services.AddScoped<InboxHandlerExecutor>();
        var builder = new ContainerBuilder();
        builder.Populate(services);
        await using var container = builder.Build();
        await using var scope = container.BeginLifetimeScope();

        var executor = scope.Resolve<InboxHandlerExecutor>();
        var handler = scope.Resolve<RecordingMessageHandler>();
        await executor.InvokeAsync(new InboxMessage
        {
            MessageId = Guid.NewGuid(),
            MessageType = "test.message",
            MessageVersion = 1,
            ConsumerName = "a",
            Payload = "\"hello\"",
            Source = "tests"
        }, CancellationToken.None);

        Assert.That(handler.Messages, Is.EqualTo(new[] { "hello" }));
    }
}
