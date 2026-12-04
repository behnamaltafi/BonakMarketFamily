using System;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>
/// Trusted server-side placement snapshot. Never bind this object from a customer request.
/// The native order does not persist its historical base currency code.
/// </summary>
internal sealed record PardakhtNovinOrderSnapshot(
    int OrderId, Guid OrderGuid, int CustomerId, int StoreId, decimal Amount,
    string BaseCurrencyCode, Guid IdempotencyKey);
