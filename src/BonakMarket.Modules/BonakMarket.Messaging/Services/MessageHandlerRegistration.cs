namespace BonakMarket.Messaging.Services;

internal sealed record MessageHandlerRegistration(string MessageType, int MessageVersion, string ConsumerName);
