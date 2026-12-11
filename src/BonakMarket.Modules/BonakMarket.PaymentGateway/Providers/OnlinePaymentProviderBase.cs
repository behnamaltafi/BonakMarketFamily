using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.Core.Widgets;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.PaymentGateway.Providers;

/// <summary>Native placement is pending-only and must never contact a bank inside PlaceOrder.</summary>
public abstract class OnlinePaymentProviderBase(string systemName,
    CheckoutPlacementEvidenceStore evidence,
    StorefrontRequestContext storefront) : PaymentMethodBase
{
    public override bool DisplayInPaymentMethodList => storefront?.Customer != null && !storefront.IsGuestCart && storefront.StoreId > 0;
    public override Widget GetPaymentInfoWidget() => null;

    public override async Task<PreProcessPaymentResult> PreProcessPaymentAsync(ProcessPaymentRequest request)
    {
        await RequireTrustedPlacementAsync(request);
        return new PreProcessPaymentResult();
    }

    public override async Task<ProcessPaymentResult> ProcessPaymentAsync(ProcessPaymentRequest request)
    {
        await RequireTrustedPlacementAsync(request);
        return new ProcessPaymentResult { NewPaymentStatus = PaymentStatus.Pending };
    }

    // Only the authenticated post-placement API may request a bank handoff.
    public override Task PostProcessPaymentAsync(PostProcessPaymentRequest request)
        => throw Unavailable();

    private async Task RequireTrustedPlacementAsync(ProcessPaymentRequest request)
    {
        if (!OnlineCheckoutPolicy.IsSupported(systemName) ||
            evidence == null || request == null || storefront?.Customer == null ||
            storefront.IsGuestCart || storefront.Customer.Id != request.CustomerId ||
            storefront.StoreId != request.StoreId || request.CustomerId <= 0 || request.StoreId <= 0 ||
            request.OrderGuid == Guid.Empty || request.PaymentMethodSystemName != systemName ||
            request.IsRecurringPayment || request.IsMultiOrder || request.IsOrderRecovery || request.IsUcpTransaction ||
            !request.ExpectedOrderTotal.HasValue || !request.MatchesExpectedOrderTotal(request.OrderTotal) ||
            !OnlineCheckoutPolicy.IsValidAmount(request.OrderTotal, request.ExpectedOrderCurrencyCode))
        {
            throw Unavailable();
        }

        // Re-read durable accepted quote, never infer from customer currency or trust a request DTO.
        var original = await evidence.ReadAsync(request.CustomerId, request.StoreId, request.OrderGuid, CancellationToken.None);
        if (original == null || original.PaymentMethodSystemName != systemName ||
            original.AcceptedTotal != request.OrderTotal || original.BaseCurrencyCode != request.ExpectedOrderCurrencyCode)
        {
            throw Unavailable();
        }
    }

    private PaymentException Unavailable()
        => new("Online payment is not available for this checkout.", systemName);
}
