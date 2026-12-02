using Microsoft.Extensions.DependencyInjection;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// Keyed resolution is limited to this composition boundary. No handler is created
// until its stored logical name and version have been resolved in the registry.
internal sealed class InboxHandlerExecutor(MessageHandlerRegistry registry, IServiceProvider services)
{
    internal Task InvokeAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var envelope = MessageEnvelopeMapper.From(message);
        var registration = registry.Resolve(envelope, message.ConsumerName);
        var invoker = services.GetRequiredKeyedService<IMessageHandlerInvoker>(registration);
        return invoker.InvokeAsync(envelope, cancellationToken);
    }
}
