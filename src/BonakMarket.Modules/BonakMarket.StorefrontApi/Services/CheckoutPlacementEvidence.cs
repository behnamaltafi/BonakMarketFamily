#nullable enable

namespace BonakMarket.StorefrontApi.Services;

/// <summary>
/// Server-generated evidence of the accepted native checkout quote. This is not bank
/// evidence or an independent proof of final pricing; it must match the committed order.
/// </summary>
public sealed record CheckoutPlacementEvidence(Guid OrderGuid, int CustomerId, int StoreId,
    string PaymentMethodSystemName, decimal AcceptedTotal, string BaseCurrencyCode, DateTime AcceptedOnUtc);
