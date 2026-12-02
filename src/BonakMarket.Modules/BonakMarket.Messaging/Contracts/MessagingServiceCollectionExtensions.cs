#nullable enable

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using BonakMarket.Messaging.Services;

namespace BonakMarket.Messaging.Contracts;

/// <summary>Registers explicitly versioned durable consumer subscriptions.</summary>
public static class MessagingServiceCollectionExtensions
{
    public static IServiceCollection AddMessageHandler<TMessage, THandler>(
        this IServiceCollection services, string messageType, int messageVersion, string consumerName)
        where THandler : class, IMessageHandler<TMessage>
    {
        ArgumentNullException.ThrowIfNull(services);
        MessageValidation.ValidateName(messageType, 200, nameof(messageType));
        MessageValidation.ValidateConsumerName(consumerName);
        if (messageVersion < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(messageVersion));
        }

        var registration = new MessageHandlerRegistration(messageType, messageVersion, consumerName);
        if (services.Any(x => x.ServiceType == typeof(MessageHandlerRegistration) &&
            !x.IsKeyedService && Equals(x.ImplementationInstance, registration)))
        {
            throw new InvalidOperationException("The durable consumer subscription is already registered.");
        }

        services.AddSingleton(registration);
        services.TryAddScoped<THandler>();
        services.AddKeyedScoped<IMessageHandlerInvoker>(registration,
            (provider, _) => new MessageHandlerInvoker<TMessage>(provider.GetRequiredService<THandler>()));

        return services;
    }
}
