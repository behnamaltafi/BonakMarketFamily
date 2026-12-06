using System;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Trusted accepted quote and original committed order identity, never request input.</summary>
internal sealed record OnlinePaymentSnapshot(int OrderId, Guid OrderGuid, int CustomerId, int StoreId,
    decimal Amount, string BaseCurrencyCode, Guid IdempotencyKey, string ProviderSystemName);
