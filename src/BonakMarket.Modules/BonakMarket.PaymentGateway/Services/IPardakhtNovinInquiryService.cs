#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Read-only inquiry for a trusted store and persisted payment identity.</summary>
public interface IPardakhtNovinInquiryService
{
    /// <summary>Returns a correlated bank observation, or null if not eligible.</summary>
    Task<PardakhtNovinInquiryResult?> ReadAsync(int storeId, Guid paymentId, CancellationToken ct);
}
