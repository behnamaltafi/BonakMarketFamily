using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.PaymentGateway.Domain;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Recovers one unresolved payment in a fresh store-scoped unit of work.</summary>
internal sealed class PaymentRecoveryWorker(SmartDbContext db, OnlinePaymentSettlementService settlement,
    ZarinpalConfigurationService configurations, ZarinpalClient client,
    OnlinePaymentCoordinator<string, ZarinpalCallbackInput> coordinator,
    BehpardakhtConfigurationService mellatConfigurations, BehpardakhtClient mellatClient,
    OnlinePaymentCoordinator<BehpardakhtCredentials, BehpardakhtCallbackInput> mellatCoordinator,
    PardakhtNovinConfigurationService pnaConfigurations, PardakhtNovinClient pnaClient,
    OnlinePaymentCoordinator<string, string> pnaCoordinator)
{
    internal async Task RecoverAsync(int storeId, Guid paymentId, string provider, DateTime cutoff, CancellationToken ct)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" ||
            db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null)
        {
            return;
        }

        var attempt = await db.Set<PaymentAttempt>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.StoreId == storeId && x.PublicId == paymentId && x.ProviderSystemName == provider, ct);
        if (attempt == null || !attempt.HoldsOrderReservation ||
            attempt.ApplicationStatus != PaymentApplicationStatus.NotApplied || attempt.UpdatedOnUtc > cutoff)
        {
            return;
        }

        if (attempt.Status == PaymentAttemptStatus.Succeeded)
        {
            await settlement.ApplyAsync(storeId, paymentId, provider, ct);
            return;
        }

        if (provider == PardakhtNovinProvider.SystemName)
        {
            await RecoverPnaAsync(attempt, ct);
            return;
        }

        if (provider == BehpardakhtProvider.SystemName)
        {
            await RecoverMellatAsync(attempt, ct);
            return;
        }

        if (provider != ZarinpalProvider.SystemName ||
            attempt.Status is not (PaymentAttemptStatus.AwaitingPayment or PaymentAttemptStatus.Unknown or PaymentAttemptStatus.Verifying) ||
            !ZarinpalClient.IsSafeAuthority(attempt.Authority) ||
            !attempt.OriginalOrderGuid.HasValue || !attempt.OriginalCustomerId.HasValue ||
            !OnlinePaymentPolicy.HasExactRialGatewayAmount(attempt))
        {
            return;
        }

        var merchant = await configurations.CredentialStore.ResolveAsync(attempt, ct);
        if (!attempt.ConfirmationStartedOnUtc.HasValue)
        {
            string status = await client.InquiryAsync(attempt, merchant, ct);
            if (status is not ("PAID" or "VERIFIED"))
            {
                return;
            }

            // This is a trusted PSP observation, not an anonymous callback. Reuse the
            // existing exclusive verification claim and amount-bound Verify operation.
            var outcome = await coordinator.ConfirmCallbackAsync(storeId, paymentId, new(attempt.Authority, "OK"), ct);
            if (outcome != OnlinePaymentCallbackOutcome.AlreadyVerified)
            {
                return;
            }
        }
        else
        {
            // No repeat of an uncertain sale/confirmation. The provider explicitly
            // documents code 101 for a previously verified authority; inquiry must
            // first confirm VERIFIED. Persist only against the original revision.
            var recovered = await client.RecoverVerifiedAsync(attempt, merchant, ct);
            if (!await coordinator.PersistRecoveredZarinpalAsync(attempt, recovered, ct))
            {
                return;
            }
        }

        await settlement.ApplyAsync(storeId, paymentId, provider, ct);
    }

    private async Task RecoverPnaAsync(PaymentAttempt attempt, CancellationToken ct)
    {
        if (attempt.Status is not (PaymentAttemptStatus.Unknown or PaymentAttemptStatus.Verifying) ||
            !attempt.ConfirmationStartedOnUtc.HasValue || !attempt.OriginalOrderGuid.HasValue ||
            !attempt.OriginalCustomerId.HasValue || !OnlinePaymentPolicy.HasExactRialGatewayAmount(attempt) ||
            !PardakhtNovinClient.IsSafeToken(attempt.Authority))
        {
            return;
        }

        var pin = await pnaConfigurations.CredentialStore.ResolveAsync(attempt, ct);
        var result = await pnaClient.InquiryAsync(attempt, pin, ct);
        if (await pnaCoordinator.PersistRecoveredPardakhtNovinAsync(attempt, result, ct))
        {
            await settlement.ApplyAsync(attempt.StoreId, attempt.PublicId, attempt.ProviderSystemName, ct);
        }
    }

    private async Task RecoverMellatAsync(PaymentAttempt attempt, CancellationToken ct)
    {
        if (attempt.Status is not (PaymentAttemptStatus.Unknown or PaymentAttemptStatus.Verifying) ||
            !attempt.ConfirmationStartedOnUtc.HasValue || !attempt.OriginalOrderGuid.HasValue ||
            !attempt.OriginalCustomerId.HasValue || !OnlinePaymentPolicy.HasExactRialGatewayAmount(attempt))
        {
            return;
        }

        var credential = BehpardakhtCredentialProtection.Parse(await mellatConfigurations.CredentialStore.ResolveAsync(attempt, ct));
        if (credential?.StandardSaleAmountConfirmed != true)
        {
            return;
        }

        var status = await mellatClient.RecoverSettlementAsync(attempt, credential, ct);
        if (await mellatCoordinator.PersistRecoveredBehpardakhtAsync(attempt, status, ct))
        {
            await settlement.ApplyAsync(attempt.StoreId, attempt.PublicId, attempt.ProviderSystemName, ct);
        }
    }
}
