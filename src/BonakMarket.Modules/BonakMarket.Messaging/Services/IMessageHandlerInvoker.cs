#nullable enable

using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Messaging.Services;

internal interface IMessageHandlerInvoker
{
    Task InvokeAsync(MessageEnvelope envelope, CancellationToken cancellationToken);
}
