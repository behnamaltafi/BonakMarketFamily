#nullable enable

using System;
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
    string? RedirectUrl);
