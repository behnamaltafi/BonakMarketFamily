using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Messaging;
using BonakMarket.Messaging.Contracts;
using BonakMarket.Messaging.Domain;
using BonakMarket.Messaging.Monitoring;

namespace BonakMarket.Messaging.Services;

// Resolve optional channel services only for this destination. Generic local
// dispatch must not require MultiSms or Identity to be installed.
internal sealed class OrderSmsTransport(SmartDbContext db, ISettingFactory settings,
    Lazy<IEnumerable<ISmsSender>> senders, Lazy<IEnumerable<IStorefrontSmsProfileService>> profiles,
    OrderSmsDispatchFence fence) : IMessageTransport
{
    internal static readonly TimeSpan MaximumAge = TimeSpan.FromHours(24);

    public ILogger Logger { get; set; } = NullLogger.Instance;

    /// <inheritdoc/>
    public string Destination => MessageDestinations.OrderSms;

    /// <inheritdoc/>
    public async Task<bool> DispatchAsync(int id, Guid lockId, CancellationToken cancellationToken)
    {
        DeliveryScope.EnsureClean(db);
        var row = await db.Set<OutboxMessage>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id &&
            x.Destination == Destination && x.RedactedOnUtc == null && x.Status == OutboxStatus.Processing &&
            x.LockId == lockId && x.LockedUntilUtc > DateTime.UtcNow, cancellationToken);
        if (row == null)
        {
            return false;
        }

        var intent = JsonSerializer.Deserialize<OrderSmsIntent>(row.Payload, OrderSmsIntent.JsonOptions);
        if (intent == null || !intent.IsValid || row.MessageType != OrderSmsIntent.DeliveryType ||
            row.MessageVersion != OrderSmsIntent.Version || row.MessageId != intent.DeliveryId() ||
            row.StoreId != intent.StoreId || row.CorrelationId != intent.OrderGuid)
        {
            throw new PermanentMessageException();
        }

        if (DateTime.UtcNow - intent.OccurredOnUtc > MaximumAge)
        {
            return await SuppressAsync(id, lockId, "sms_expired", cancellationToken);
        }

        var sender = senders.Value.SingleOrDefault();
        var profile = profiles.Value.SingleOrDefault();
        if (sender == null || profile == null)
        {
            return await SuppressAsync(id, lockId, "sms_channel_unavailable", cancellationToken);
        }

        // Re-read the actual committed order, scope, policy and customer preference.
        var order = await OrderSmsNotificationPolicy.GetDispatchOrderAsync(db, settings, intent.OrderGuid,
            intent.CustomerId, intent.StoreId, intent.Kind, cancellationToken);
        if (order == null)
        {
            return await SuppressAsync(id, lockId, "sms_not_eligible", cancellationToken);
        }

        string phone = SmsPhoneNormalizer.Normalize(await profile.GetVerifiedPhoneAsync(intent.CustomerId, cancellationToken));
        if (phone == null)
        {
            return await SuppressAsync(id, lockId, "sms_no_verified_phone", cancellationToken);
        }

        string number = order.GetOrderNumber();
        if (string.IsNullOrWhiteSpace(number) || number.Length > 500 || number.Any(char.IsControl))
        {
            return await SuppressAsync(id, lockId, "sms_invalid_order_number", cancellationToken);
        }

        var request = new SmsSendRequest(phone, null)
        {
            DeliveryMode = SmsDeliveryMode.Template,
            TemplateKey = intent.TemplateKey(OrderSmsNotificationPolicy.HasConfirmedPayment(order)),
            TemplateParameters = new Dictionary<string, string> { ["OrderNumber"] = number }
        };

        cancellationToken.ThrowIfCancellationRequested();
        if (!await fence.BeginAsync(id, lockId, cancellationToken))
        {
            return false;
        }

        // No open database transaction at this point. A timeout, cancellation,
        // crash or unrecorded acceptance cannot cause automatic/manual resend.
        try
        {
            var result = await sender.SendAsync(request, cancellationToken);
            if (result == null || string.IsNullOrWhiteSpace(result.Provider) ||
                string.IsNullOrWhiteSpace(result.MessageId))
            {
                MessagingMetrics.OrderSmsOutcome("requires_review");
                return true;
            }

            using var finalize = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            bool accepted = await fence.AcceptAsync(id, lockId, finalize.Token);
            MessagingMetrics.OrderSmsOutcome(accepted ? "accepted" : "requires_review");
            return true;
        }
        catch (Exception ex)
        {
            // The fence is a committed disposition even if history or finalization
            // failed. Never log recipient, payload, or provider exception text.
            Logger.LogWarning("Order SMS requires reconciliation. Row={RowId}; ErrorType={ErrorType}", id, ex.GetType().Name);
            MessagingMetrics.OrderSmsOutcome("requires_review");
            return true;
        }
    }

    private async Task<bool> SuppressAsync(int id, Guid owner, string code, CancellationToken ct)
    {
        bool changed = await fence.SuppressAsync(id, owner, code, ct);
        if (changed)
        {
            MessagingMetrics.OrderSmsOutcome("suppressed");
        }

        return changed;
    }
}
