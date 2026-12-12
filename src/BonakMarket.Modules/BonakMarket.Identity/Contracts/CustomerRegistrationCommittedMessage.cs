#nullable enable

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Identity.Contracts;

/// <summary>Durable fact for a newly committed OTP registration; contains no phone, email or OTP.</summary>
public sealed record CustomerRegistrationCommittedMessage(int CustomerId, Guid CustomerGuid, int StoreId)
{
    public const string MessageType = "identity.customer-registered";
    public const int Version = 1;
    public const string Source = "BonakMarket.Identity";

    /// <summary>Creates a stable envelope for one newly registered native identity.</summary>
    public MessageEnvelope CreateEnvelope()
    {
        if (CustomerId <= 0 || CustomerGuid == Guid.Empty || StoreId <= 0)
        {
            throw new ArgumentException("A committed customer and registration store are required.");
        }

        // Separate message namespace from the native customer identifier.
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(Source + ":" + MessageType + ":" + CustomerGuid.ToString("D")));
        var id = new Guid(hash.AsSpan(0, 16));
        return new MessageEnvelope
        {
            MessageId = id,
            MessageType = MessageType,
            MessageVersion = Version,
            Source = Source,
            StoreId = StoreId,
            CorrelationId = id,
            PartitionKey = "customer:" + CustomerId.ToString(CultureInfo.InvariantCulture),
            Payload = JsonSerializer.Serialize(this, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        };
    }

    /// <summary>Validates immutable routing and business identity before consuming the fact.</summary>
    public bool MatchesEnvelope(MessageEnvelope envelope)
    {
        if (envelope is null || CustomerId <= 0 || CustomerGuid == Guid.Empty || StoreId <= 0)
        {
            return false;
        }

        var expected = CreateEnvelope();
        return envelope.MessageId == expected.MessageId &&
            envelope.MessageType == expected.MessageType &&
            envelope.MessageVersion == expected.MessageVersion &&
            envelope.Source == expected.Source &&
            envelope.StoreId == expected.StoreId &&
            envelope.CorrelationId == expected.CorrelationId &&
            envelope.PartitionKey == expected.PartitionKey;
    }
}
