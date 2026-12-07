using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Read-only scoped history using the existing payment attempt entity.</summary>
public sealed class PaymentHistoryQueries(SmartDbContext db)
{
    internal Task<PaymentDetailsModel> DetailsAsync(int storeId, Guid paymentId, CancellationToken ct)
        => db.Set<PaymentAttempt>().AsNoTracking()
            .Where(x => x.StoreId == storeId && x.PublicId == paymentId &&
                (x.ProviderSystemName == PardakhtNovinProvider.SystemName ||
                 x.ProviderSystemName == ZarinpalProvider.SystemName ||
                 x.ProviderSystemName == BehpardakhtProvider.SystemName))
            .Select(x => new PaymentDetailsModel
            {
                PaymentId = x.PublicId,
                OrderId = x.OrderId,
                Provider = x.ProviderSystemName == PardakhtNovinProvider.SystemName ? PaymentGatewayCatalog.PardakhtNovin :
                    x.ProviderSystemName == ZarinpalProvider.SystemName ? PaymentGatewayCatalog.Zarinpal : PaymentGatewayCatalog.Behpardakht,
                Amount = x.Amount,
                CurrencyCode = x.CurrencyCode,
                Status = (int)x.Status,
                ApplicationStatus = (int)x.ApplicationStatus,
                CreatedOnUtc = x.CreatedOnUtc,
                UpdatedOnUtc = x.UpdatedOnUtc,
                ConfirmationStartedOnUtc = x.ConfirmationStartedOnUtc,
                ConfirmationObservedOnUtc = x.ConfirmationObservedOnUtc,
                VerifiedOnUtc = x.VerifiedOnUtc,
                ReferenceId = x.Status == PaymentAttemptStatus.Succeeded ? x.ReferenceId : null,
                ConfirmationResponseStatus = x.ConfirmationResponseStatus,
                HoldsReservation = x.HoldsOrderReservation
            }).SingleOrDefaultAsync(ct);

    internal IQueryable<PaymentHistoryRowModel> Rows(int storeId, string provider, PaymentHistoryFilterModel filter = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (!PaymentGatewayCatalog.IsFilter(provider))
        {
            throw new ArgumentException("Unsupported provider filter.", nameof(provider));
        }

        var attempts = db.Set<PaymentAttempt>().AsNoTracking().Where(x => x.StoreId == storeId &&
            (x.ProviderSystemName == PardakhtNovinProvider.SystemName ||
                x.ProviderSystemName == ZarinpalProvider.SystemName ||
                x.ProviderSystemName == BehpardakhtProvider.SystemName));
        if (provider != "all")
        {
            string systemName = PaymentGatewayCatalog.SystemName(provider);
            attempts = attempts.Where(x => x.ProviderSystemName == systemName);
        }

        if (filter != null)
        {
            if (filter.OrderId.HasValue)
            {
                attempts = attempts.Where(x => x.OrderId == filter.OrderId.Value);
            }
            if (filter.PaymentId.HasValue)
            {
                attempts = attempts.Where(x => x.PublicId == filter.PaymentId.Value);
            }
            if (filter.Status.HasValue)
            {
                attempts = attempts.Where(x => (int)x.Status == filter.Status.Value);
            }
            if (filter.FromUtc.HasValue)
            {
                attempts = attempts.Where(x => x.CreatedOnUtc >= filter.FromUtc.Value);
            }
            if (filter.ToUtc.HasValue)
            {
                attempts = attempts.Where(x => x.CreatedOnUtc <= filter.ToUtc.Value);
            }
        }

        return attempts.Select(x => new PaymentHistoryRowModel
        {
            Id = x.Id,
            PaymentId = x.PublicId,
            OrderId = x.OrderId,
            Provider = x.ProviderSystemName == PardakhtNovinProvider.SystemName ? PaymentGatewayCatalog.PardakhtNovin :
                x.ProviderSystemName == ZarinpalProvider.SystemName ? PaymentGatewayCatalog.Zarinpal : PaymentGatewayCatalog.Behpardakht,
            Amount = x.Amount,
            CurrencyCode = x.CurrencyCode,
            Status = (int)x.Status,
            ApplicationStatus = (int)x.ApplicationStatus,
            CreatedOnUtc = x.CreatedOnUtc,
            UpdatedOnUtc = x.UpdatedOnUtc
        });
    }
}
