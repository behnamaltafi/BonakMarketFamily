using System;
using System.Linq;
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
    internal IQueryable<PaymentHistoryRowModel> Rows(int storeId, string provider)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storeId);
        if (provider is not ("all" or "pna" or "zarinpal" or "behpardakht"))
        {
            throw new ArgumentException("Unsupported provider filter.", nameof(provider));
        }

        var attempts = db.Set<PaymentAttempt>().AsNoTracking().Where(x => x.StoreId == storeId &&
            (x.ProviderSystemName == PardakhtNovinProvider.SystemName ||
                x.ProviderSystemName == ZarinpalProvider.SystemName ||
                x.ProviderSystemName == BehpardakhtProvider.SystemName));
        if (provider != "all")
        {
            string systemName = provider == "pna" ? PardakhtNovinProvider.SystemName :
                provider == "zarinpal" ? ZarinpalProvider.SystemName : BehpardakhtProvider.SystemName;
            attempts = attempts.Where(x => x.ProviderSystemName == systemName);
        }

        return attempts.Select(x => new PaymentHistoryRowModel
        {
            Id = x.Id,
            PaymentId = x.PublicId,
            OrderId = x.OrderId,
            Provider = x.ProviderSystemName == PardakhtNovinProvider.SystemName ? "pna" :
                x.ProviderSystemName == ZarinpalProvider.SystemName ? "zarinpal" : "behpardakht",
            Amount = x.Amount,
            CurrencyCode = x.CurrencyCode,
            Status = (int)x.Status,
            ApplicationStatus = (int)x.ApplicationStatus,
            CreatedOnUtc = x.CreatedOnUtc,
            UpdatedOnUtc = x.UpdatedOnUtc
        });
    }
}
