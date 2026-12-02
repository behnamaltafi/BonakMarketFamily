using System.Text;
using System.Text.Json;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Messaging.Services;

internal static class MessageValidation
{
    internal const int MaxPayloadBytes = 256 * 1024;
    internal const int MaxHeaderBytes = 16 * 1024;

    internal static void Validate(MessageEnvelope message, string route)
    {
        ArgumentNullException.ThrowIfNull(message);
        ValidateName(message.MessageType, 200, nameof(message.MessageType));
        ValidateName(message.Source, 120, nameof(message.Source));
        ValidateName(route, 120, nameof(route));

        if (message.MessageId == Guid.Empty)
        {
            throw new ArgumentException("Message ID must be stable and non-empty.", nameof(message));
        }

        if (message.MessageVersion < 1 || message.MaxAttempts is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(message), "Invalid message version or retry limit.");
        }

        if (message.PartitionKey?.Length > 200 || message.StoreId <= 0 ||
            message.AvailableOnUtc is DateTime available && available.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Invalid partition, store or UTC scheduling time.", nameof(message));
        }

        ValidateJson(message.Payload, MaxPayloadBytes, false, nameof(message.Payload));
        if (message.Headers != null)
        {
            ValidateJson(message.Headers, MaxHeaderBytes, true, nameof(message.Headers));
        }
    }

    internal static void ValidateName(string value, int maxLength, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Trim() != value)
        {
            throw new ArgumentException("Invalid messaging identifier.", parameter);
        }
    }

    internal static void ValidateConsumerName(string value)
    {
        ValidateName(value, 120, nameof(value));
        if (value.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_')))
        {
            throw new ArgumentException("Consumer names must use lowercase ASCII identifiers.", nameof(value));
        }
    }

    private static void ValidateJson(string json, int maxBytes, bool requireObject, string parameter)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > maxBytes)
        {
            throw new ArgumentException("Message JSON is missing or exceeds its size limit.", parameter);
        }

        using var document = JsonDocument.Parse(json);
        if (requireObject)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Message headers must be a JSON object.", parameter);

            foreach (var header in document.RootElement.EnumerateObject())
            {
                string name = string.Concat(header.Name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
                if (name is "authorization" or "proxyauthorization" or "cookie" or "setcookie" or
                    "apikey" or "xapikey" or "accesstoken" or "refreshtoken" or "password" or "otp" or "clientsecret")
                {
                    throw new ArgumentException("Authentication and secret headers must not be persisted.", parameter);
                }
            }
        }
    }
}
