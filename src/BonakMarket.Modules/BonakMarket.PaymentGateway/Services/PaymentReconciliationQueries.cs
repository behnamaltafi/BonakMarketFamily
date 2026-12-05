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

/// <summary>Read-only detection of unresolved online payment attempts; age is never proof of bank failure.</summary>
public sealed class PaymentReconciliationQueries(SmartDbContext db)
{
    internal IQueryable<PaymentReconciliationRowModel> Candidates(int? storeId, DateTime utcNow, string provider = "all")
    {
        if (utcNow.Kind != DateTimeKind.Utc || storeId is <= 0)
        {
            throw new ArgumentException("A valid store scope and UTC observation time are required.");
        }

        // Operational review thresholds, not bank token TTL or a release policy.
        var requestCutoff = utcNow.AddMinutes(-2);
        var createdCutoff = utcNow.AddMinutes(-10);
        var awaitingCutoff = utcNow.AddMinutes(-30);
        var query = db.Set<PaymentAttempt>().AsNoTracking()
            .Where(x => x.ProviderSystemName == PardakhtNovinProvider.SystemName ||
                x.ProviderSystemName == ZarinpalProvider.SystemName ||
                x.ProviderSystemName == BehpardakhtProvider.SystemName);
        if (provider != "all")
        {
            string systemName = provider switch
            {
                "pna" => PardakhtNovinProvider.SystemName,
                "zarinpal" => ZarinpalProvider.SystemName,
                "behpardakht" => BehpardakhtProvider.SystemName,
                _ => throw new ArgumentException("Unsupported provider filter.", nameof(provider))
            };
            query = query.Where(x => x.ProviderSystemName == systemName);
        }
        if (storeId.HasValue)
        {
            query = query.Where(x => x.StoreId == storeId.Value);
        }

        return query.Where(x =>
            x.ApplicationStatus == PaymentApplicationStatus.RequiresReview ||
            (x.Status == PaymentAttemptStatus.Succeeded && x.ApplicationStatus != PaymentApplicationStatus.Applied) ||
            x.Status == PaymentAttemptStatus.Unknown ||
            ((x.Status == PaymentAttemptStatus.Initiating || x.Status == PaymentAttemptStatus.Verifying) &&
                x.UpdatedOnUtc <= requestCutoff) ||
            (x.Status == PaymentAttemptStatus.Created && x.UpdatedOnUtc <= createdCutoff) ||
            (x.Status == PaymentAttemptStatus.AwaitingPayment &&
                (x.UpdatedOnUtc <= awaitingCutoff || x.ExpiresOnUtc <= utcNow)))
            .Select(x => new PaymentReconciliationRowModel
            {
                Id = x.Id, PaymentId = x.PublicId, OrderId = x.OrderId,
                Provider = x.ProviderSystemName == PardakhtNovinProvider.SystemName ? "pna" :
                    x.ProviderSystemName == ZarinpalProvider.SystemName ? "zarinpal" : "behpardakht",
                Amount = x.Amount, CurrencyCode = x.CurrencyCode, UpdatedOnUtc = x.UpdatedOnUtc,
                ConfirmationResponseStatus = x.ConfirmationResponseStatus,
                ConfirmationReportedAmount = x.ConfirmationReportedAmount,
                HoldsReservation = x.HoldsOrderReservation,
                Reason = x.ApplicationStatus == PaymentApplicationStatus.RequiresReview ? "ReviewRequired" :
                    x.Status == PaymentAttemptStatus.Succeeded ? "VerifiedNotApplied" :
                    x.Status == PaymentAttemptStatus.Unknown && x.ConfirmationReportedAmount.HasValue &&
                        x.ConfirmationReportedAmount.Value != x.GatewayAmount ? "AmountMismatch" :
                    x.Status == PaymentAttemptStatus.Unknown && x.ConfirmationMatchesRequest == true ? "ConfirmationUnproven" :
                    x.Status == PaymentAttemptStatus.Unknown && x.Authority == null ? "AuthorityMissing" :
                    x.Status == PaymentAttemptStatus.Unknown ? "UnknownOutcome" :
                    x.Status == PaymentAttemptStatus.Initiating ? "StaleInitiation" :
                    x.Status == PaymentAttemptStatus.Verifying ? "StaleConfirmation" :
                    x.Status == PaymentAttemptStatus.Created ? "StaleReservation" :
                    "AwaitingReview"
            });
    }
}
