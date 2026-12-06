namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Server-side verification observation. No card data or inferred bank amount is retained.</summary>
internal sealed record ZarinpalVerificationResult(int? Status, string ReferenceId = null)
{
    internal bool HasMatchingReference => Status is 100 or 101 && ReferenceId != null;
}
