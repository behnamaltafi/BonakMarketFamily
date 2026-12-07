using System;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>A token response is not evidence that a customer has paid.</summary>
internal sealed class PardakhtNovinSaleResult(int? bankStatus, string token = null, Uri redirectUrl = null)
{
    public int? BankStatus { get; } = bankStatus;
    public string Token { get; } = token;
    public Uri RedirectUrl { get; } = redirectUrl;
    public bool HasToken => Token != null && RedirectUrl != null;
}
