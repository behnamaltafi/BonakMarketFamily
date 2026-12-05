#nullable enable

using System;
using System.Text.Json.Serialization;
using BonakMarket.StorefrontApi.Models;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>A customer-safe payment attempt. Native order status remains authoritative for fulfillment.</summary>
public sealed record StorefrontPaymentDto(
    Guid PaymentId,
    int OrderId,
    string Provider,
    long Amount,
    string CurrencyCode,
    string Status,
    string ApplicationStatus,
    OrderStatusDto OrderPaymentStatus,
    bool IsOrderPaid,
    bool RequiresReconciliation,
    DateTime CreatedOnUtc,
    DateTime UpdatedOnUtc,
    string? RedirectUrl)
{
    /// <summary>Returned only for the first durably committed bank handoff; never in history.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StorefrontPaymentHandoffDto? Handoff { get; init; }
}
