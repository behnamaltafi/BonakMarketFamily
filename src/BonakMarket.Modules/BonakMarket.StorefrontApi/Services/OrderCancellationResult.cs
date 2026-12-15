namespace BonakMarket.StorefrontApi.Services;

internal enum OrderCancellationResult
{
    Cancelled,
    NotFound,
    NotAllowed,
    Unavailable
}
