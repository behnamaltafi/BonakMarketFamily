using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Data;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;

namespace BonakMarket.Messaging.Services;

// Only native identities and the observed queue timestamp, never recipient data.
internal sealed record StockSmsIntent(int SubscriptionId, int CustomerId, int StoreId,
    int ProductId, DateTime QueuedOnUtc)
{
    internal const string MessageType = "customer.stock.sms.delivery";
    internal const int Version = 1;
    internal const string TemplateKey = "BACKINSTOCK";
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal bool IsValid => SubscriptionId > 0 && CustomerId > 0 && StoreId > 0 &&
        ProductId > 0 && QueuedOnUtc.Kind == DateTimeKind.Utc && QueuedOnUtc != default;

    internal Guid DeliveryId()
    {
        string key = FormattableString.Invariant($"stock-sms:v1:{SubscriptionId}:{CustomerId}:{StoreId}:{ProductId}:{QueuedOnUtc.Ticks}");
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
    }

    internal MessageEnvelope Envelope() => new()
    {
        MessageId = DeliveryId(),
        MessageType = StockSmsIntent.MessageType,
        MessageVersion = Version,
        Payload = JsonSerializer.Serialize(this, JsonOptions),
        Source = "BonakMarket.Messaging",
        StoreId = StoreId
    };

    internal static StockSmsIntent Read(OutboxMessage row)
    {
        if (row.Destination != MessageDestinations.StockSms || row.MessageType != MessageType ||
            row.MessageVersion != Version || row.RedactedOnUtc != null)
        {
            return null;
        }

        try
        {
            var intent = JsonSerializer.Deserialize<StockSmsIntent>(row.Payload, JsonOptions);
            return intent != null && intent.IsValid && row.MessageId == intent.DeliveryId() &&
                row.StoreId == intent.StoreId ? intent : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal IQueryable<BackInStockSubscription> Match(IQueryable<BackInStockSubscription> subscriptions)
        => subscriptions.Where(x => x.Id == SubscriptionId && x.CustomerId == CustomerId &&
            x.StoreId == StoreId && x.ProductId == ProductId &&
            x.Channel == StockNotificationChannel.Sms && x.QueuedOnUtc == QueuedOnUtc);

    internal IQueryable<BackInStockSubscription> Match(SmartDbContext db) => Match(db.BackInStockSubscriptions);
}
