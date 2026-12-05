using System;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Provisional request observation, not evidence of payment.</summary>
internal sealed record ZarinpalSaleResult(int? Status, string Authority = null, Uri RedirectUrl = null);
