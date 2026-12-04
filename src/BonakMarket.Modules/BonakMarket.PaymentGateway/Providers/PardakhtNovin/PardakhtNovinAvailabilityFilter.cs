using System;
using System.Threading.Tasks;
using BonakMarket.Core.Checkout.Payment;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Excludes the unfinished provider through the native payment filter discovery.</summary>
public sealed class PardakhtNovinAvailabilityFilter : IPaymentMethodFilter
{
    public Task<bool> IsExcludedAsync(PaymentFilterRequest request)
        => Task.FromResult(string.Equals(request.PaymentProvider?.Metadata.SystemName,
            PardakhtNovinProvider.SystemName, StringComparison.OrdinalIgnoreCase));
}
