using System.Text.Json;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Messaging.Services;

internal sealed class MessageHandlerInvoker<TMessage>(IMessageHandler<TMessage> handler) : IMessageHandlerInvoker
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public Task InvokeAsync(MessageEnvelope envelope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var message = JsonSerializer.Deserialize<TMessage>(envelope.Payload, Options);
        if (message is null)
        {
            throw new JsonException("The message payload must not deserialize to null.");
        }

        return handler.HandleAsync(message, envelope, cancellationToken);
    }
}
