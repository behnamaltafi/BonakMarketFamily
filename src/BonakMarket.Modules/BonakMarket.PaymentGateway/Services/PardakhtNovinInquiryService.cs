using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Operator-initiated read-only inquiry scoped to the selected store and original merchant.</summary>
internal sealed class PardakhtNovinInquiryService(SmartDbContext db, PardakhtNovinConfigurationService settings,
    PardakhtNovinClient client) : IPardakhtNovinInquiryService
{
    public async Task<PardakhtNovinInquiryResult> ReadAsync(int storeId, Guid paymentId, CancellationToken ct)
    {
        if (storeId <= 0 || paymentId == Guid.Empty || db.Database.CurrentTransaction != null ||
            System.Transactions.Transaction.Current != null || db.ChangeTracker.HasChanges())
        {
            return null;
        }

        var attempt = await db.Set<PaymentAttempt>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.StoreId == storeId && x.PublicId == paymentId &&
            x.ProviderSystemName == PardakhtNovinProvider.SystemName, ct);
        if (attempt == null || !attempt.HoldsOrderReservation ||
            !PardakhtNovinClient.IsSafeToken(attempt.Authority) ||
            !OnlinePaymentPolicy.HasExactRialGatewayAmount(attempt) ||
            !attempt.OriginalOrderGuid.HasValue || !attempt.OriginalCustomerId.HasValue)
        {
            return null;
        }

        var pin = await settings.CredentialStore.ResolveAsync(attempt, ct);
        return await client.InquiryAsync(attempt, pin, ct);
    }
}
