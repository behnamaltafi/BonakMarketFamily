using System;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Trusted browser handoff; RefId is sent only as an HTML form POST when required.</summary>
internal sealed record OnlinePaymentHandoff(Uri Url, string FormRefId = null)
{
    internal string Method => FormRefId == null ? "GET" : "POST";
}
