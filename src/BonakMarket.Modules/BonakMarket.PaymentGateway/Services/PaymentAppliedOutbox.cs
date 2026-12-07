using System;
using System.Globalization;
using System.Text.Json;
using BonakMarket.Messaging.Contracts;
using BonakMarket.PaymentGateway.Contracts;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Builds the immutable durable event from the existing payment aggregate.</summary>
internal static class PaymentAppliedOutbox
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    internal static MessageEnvelope Create(PaymentAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (attempt.Status != PaymentAttemptStatus.Succeeded ||
            attempt.ApplicationStatus != PaymentApplicationStatus.Applied ||
            !attempt.HoldsOrderReservation || !attempt.VerifiedOnUtc.HasValue ||
            attempt.PublicId == Guid.Empty || attempt.OrderId <= 0 || attempt.StoreId <= 0 ||
            !attempt.OriginalOrderGuid.HasValue || attempt.OriginalOrderGuid.Value == Guid.Empty ||
            attempt.Amount <= 0 || attempt.CurrencyCode != "IRR")
        {
            throw new InvalidOperationException("Only a verified and applied payment can produce a settlement event.");
        }

        var payload = new PaymentAppliedMessage(attempt.PublicId, attempt.OrderId,
            attempt.OriginalOrderGuid.Value, attempt.StoreId, attempt.Amount, attempt.CurrencyCode);

        return new MessageEnvelope
        {
            // Reserve this identity exclusively for payment.applied. Other message types
            // must use a distinct deterministic identity.
            MessageId = attempt.PublicId,
            MessageType = PaymentAppliedMessage.MessageType,
            MessageVersion = PaymentAppliedMessage.Version,
            Source = "BonakMarket.PaymentGateway",
            CorrelationId = attempt.PublicId,
            StoreId = attempt.StoreId,
            PartitionKey = "order:" + attempt.OrderId.ToString(CultureInfo.InvariantCulture),
            Payload = JsonSerializer.Serialize(payload, Options)
        };
    }
}
