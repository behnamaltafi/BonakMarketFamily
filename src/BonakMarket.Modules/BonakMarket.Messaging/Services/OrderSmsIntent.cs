using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BonakMarket.Core.Messaging;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Messaging.Services;

// No phone number, message body, payment credentials or customer profile in the queue.
internal sealed record OrderSmsIntent(Guid OrderGuid, int CustomerId, int StoreId,
    CustomerNotificationKind Kind, bool PaidAtPlacement, DateTime OccurredOnUtc)
{
    internal const string IntentType = "customer.order.sms.intent";
    internal const string DeliveryType = "customer.order.sms.delivery";
    internal const int Version = 1;
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal bool IsValid => OrderGuid != Guid.Empty && CustomerId > 0 && StoreId > 0 &&
        Enum.IsDefined(Kind) && Kind != CustomerNotificationKind.BackInStock && (!PaidAtPlacement || Kind == CustomerNotificationKind.OrderPlaced) &&
        OccurredOnUtc.Kind == DateTimeKind.Utc && OccurredOnUtc != default;

    // Stable per recipient/store/order/milestone/channel; do not change v1 encoding.
    internal Guid DeliveryId()
    {
        string key = FormattableString.Invariant($"order-sms:v1:{OrderGuid:N}:{CustomerId}:{StoreId}:{(int)Kind}");
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
    }

    internal string TemplateKey(bool currentlyPaid) => Kind switch
    {
        CustomerNotificationKind.OrderPlaced => PaidAtPlacement && currentlyPaid ? "ORDERPLACEDPAID" : "ORDERPLACED",
        CustomerNotificationKind.PaymentConfirmed => "ORDERPAYMENTCONFIRMED",
        CustomerNotificationKind.OrderShipped => "ORDERSHIPPED",
        CustomerNotificationKind.OrderDelivered => "ORDERDELIVERED",
        CustomerNotificationKind.OrderCancelled => "ORDERCANCELLED",
        _ => throw new PermanentMessageException()
    };

    internal MessageEnvelope Envelope(bool delivery, Guid messageId) => new()
    {
        MessageId = messageId,
        MessageType = delivery ? DeliveryType : IntentType,
        MessageVersion = Version,
        Payload = JsonSerializer.Serialize(this, JsonOptions),
        Source = "BonakMarket.Messaging",
        CorrelationId = OrderGuid,
        // Intents with the same logical milestone share a partition. Delivery is
        // not partition-blocked by an uncertain previous milestone.
        PartitionKey = delivery ? null : "order-sms-intent:" + DeliveryId().ToString("N"),
        StoreId = StoreId
    };
}
