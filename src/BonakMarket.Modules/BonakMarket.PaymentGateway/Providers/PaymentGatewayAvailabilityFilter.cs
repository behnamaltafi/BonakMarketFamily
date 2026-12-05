using System;
using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Payment;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Providers;

/// <summary>Native discovery filter excludes unfinished online providers even if activated by an administrator.</summary>
public sealed class PaymentGatewayAvailabilityFilter : IPaymentMethodFilter
{
    public Task<bool> IsExcludedAsync(PaymentFilterRequest request)
    {
        var systemName = request.PaymentProvider?.Metadata.SystemName;
        return Task.FromResult(string.Equals(systemName, PardakhtNovinProvider.SystemName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(systemName, ZarinpalProvider.SystemName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(systemName, BehpardakhtProvider.SystemName, StringComparison.OrdinalIgnoreCase));
    }
}
