using System;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Provisional bank response. A token must be handed off via form POST, not URL query.</summary>
internal sealed record BehpardakhtSaleResult(int? Status, string RefId = null)
{
    internal static readonly Uri PaymentFormAction = new("https://bpm.shaparak.ir/pgwchannel/startpay.mellat");
}
