namespace BonakMarket.Messaging.Services;

// Safe error code; never embeds payloads or credentials.
internal sealed class MessageRoutingException(string code) : InvalidOperationException(code)
{
    internal string Code { get; } = code;
}
