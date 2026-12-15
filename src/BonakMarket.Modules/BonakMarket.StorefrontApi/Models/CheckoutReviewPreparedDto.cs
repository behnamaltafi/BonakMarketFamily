#nullable enable
namespace BonakMarket.StorefrontApi.Models;

public sealed record CheckoutReviewPreparedDto(Guid SessionId, int Revision);
