namespace BonakMarket.PaymentGateway.Services;

/// <summary>Provider-specific token response normalized without claiming payment success.</summary>
internal sealed record OnlinePaymentSaleObservation(string Authority, OnlinePaymentHandoff Handoff)
{
    internal bool HasToken => Authority != null && Handoff?.Url != null;
}
