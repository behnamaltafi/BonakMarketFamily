using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Messaging.Services;

internal sealed class MessageHandlerRegistry
{
    private readonly ILookup<(string Type, int Version), MessageHandlerRegistration> _subscriptions;

    public MessageHandlerRegistry(IEnumerable<MessageHandlerRegistration> registrations)
    {
        var entries = registrations.ToArray();
        if (entries.Distinct().Count() != entries.Length)
        {
            throw new InvalidOperationException("Duplicate durable consumer subscription.");
        }

        _subscriptions = entries.ToLookup(x => (x.MessageType, x.MessageVersion));
    }

    internal string[] ResolveConsumers(MessageEnvelope message)
    {
        var names = _subscriptions[(message.MessageType, message.MessageVersion)]
            .Select(x => x.ConsumerName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        if (names.Length == 0)
        {
            throw new MessageRoutingException("message_subscription_not_found");
        }

        return names;
    }

    internal MessageHandlerRegistration Resolve(MessageEnvelope message, string consumerName)
    {
        return _subscriptions[(message.MessageType, message.MessageVersion)]
            .SingleOrDefault(x => x.ConsumerName == consumerName)
            ?? throw new MessageRoutingException("message_subscription_not_found");
    }
}
