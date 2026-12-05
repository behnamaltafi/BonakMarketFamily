using System;
using BonakMarket.PaymentGateway.Services;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>
/// Trusted server-side placement snapshot. Never bind this object from a customer request.
/// The native order does not persist its historical base currency code.
/// </summary>
internal sealed record PardakhtNovinOrderSnapshot(
    int OrderId, Guid OrderGuid, int CustomerId, int StoreId, decimal Amount,
    string BaseCurrencyCode, Guid IdempotencyKey)
{
    internal OnlinePaymentSnapshot ToOnline()
        => new(OrderId, OrderGuid, CustomerId, StoreId, Amount, BaseCurrencyCode, IdempotencyKey,
            PardakhtNovinProvider.SystemName);

    internal static PardakhtNovinOrderSnapshot FromOnline(OnlinePaymentSnapshot snapshot)
        => snapshot?.ProviderSystemName == PardakhtNovinProvider.SystemName
            ? new(snapshot.OrderId, snapshot.OrderGuid, snapshot.CustomerId, snapshot.StoreId,
                snapshot.Amount, snapshot.BaseCurrencyCode, snapshot.IdempotencyKey)
            : null;
}
