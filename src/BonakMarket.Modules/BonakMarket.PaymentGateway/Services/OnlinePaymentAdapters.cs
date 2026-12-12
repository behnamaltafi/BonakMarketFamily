using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.PaymentGateway.Providers.Zarinpal;
using BonakMarket.PaymentGateway.Providers.Behpardakht;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Only provider wire details vary; all reservation, replay and transaction handling is shared.</summary>
internal static class OnlinePaymentAdapters
{
    internal static OnlinePaymentAdapter<string, string> PardakhtNovin(
        PardakhtNovinConfigurationService settings, PardakhtNovinClient client)
        => new(PardakhtNovinProvider.SystemName, settings.CredentialStore, settings.CredentialStore.ResolveAsync,
            async (attempt, pin, callback, ct) =>
            {
                var response = await client.RequestAsync(attempt, pin, callback, ct);
                return response.HasToken ? new(response.Token, new(response.RedirectUrl)) : null;
            },
            (attempt, token) => (PardakhtNovinClient.IsSafeToken(token) &&
                PardakhtNovinClient.IsSafeToken(attempt.Authority) &&
                CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(attempt.Authority),
                    Encoding.UTF8.GetBytes(token)), null),
            async (attempt, pin, _, ct) =>
            {
                var response = await client.ConfirmAsync(attempt, pin, ct);
                return new(response.BankStatus, response.ReferenceId, response.ReportedAmount,
                    response.HasMatchingConfirmation,
                    response.HasMatchingConfirmation && response.BankStatus == 0 &&
                        response.ReportedAmount == attempt.GatewayAmount ? response.ReportedAmount : null);
            });

    internal static OnlinePaymentAdapter<string, ZarinpalCallbackInput> Zarinpal(
        ZarinpalConfigurationService settings, ZarinpalClient client)
        => new(ZarinpalProvider.SystemName, settings.CredentialStore, settings.CredentialStore.ResolveAsync,
            async (attempt, merchant, callback, ct) =>
            {
                var response = await client.RequestAsync(attempt, merchant, callback, ct);
                return response.Authority != null && response.RedirectUrl != null
                    ? new(response.Authority, new(response.RedirectUrl)) : null;
            },
            (attempt, callback) => (callback?.TryMatch(attempt) == true, null),
            async (attempt, merchant, _, ct) =>
            {
                var response = await client.VerifyAsync(attempt, merchant, ct);
                // Verify v4 submits the original merchant, authority and amount. A successful
                // response binds that request; the amount is not a response field.
                return new(response.Status, response.ReferenceId, null, response.HasMatchingReference,
                    response.HasMatchingReference ? attempt.GatewayAmount : null);
            },
            (attempt, callback) => callback?.IsUnsuccessfulReturn(attempt) == true);

    internal static OnlinePaymentAdapter<BehpardakhtCredentials, BehpardakhtCallbackInput> Behpardakht(
        BehpardakhtConfigurationService settings, BehpardakhtClient client)
        => new(BehpardakhtProvider.SystemName, settings.CredentialStore,
            async (attempt, ct) => BehpardakhtCredentialProtection.Parse(await settings.CredentialStore.ResolveAsync(attempt, ct))
                ?? throw new InvalidOperationException("Invalid terminal configuration."),
            async (attempt, credential, callback, ct) =>
            {
                var response = await client.RequestAsync(attempt, credential, callback, DateTimeOffset.UtcNow, ct);
                return response.RefId != null
                    ? new(response.RefId, new(BehpardakhtSaleResult.PaymentFormAction, response.RefId)) : null;
            },
            (attempt, callback) => callback != null && callback.TryMatch(attempt, out long reference)
                ? (true, reference.ToString(CultureInfo.InvariantCulture)) : (false, null),
            async (attempt, credential, callback, ct) =>
            {
                var status = await client.VerifySettleAsync(attempt, credential, callback, ct);
                // The terminal contract, not the browser, binds the original amount to the
                // authenticated sale order and reference. Unknown/discounted contracts remain provisional.
                if (!credential.StandardSaleAmountConfirmed)
                {
                    return new(status);
                }

                // Code 43 proves verification, not settlement. Issue one distinct settle
                // operation within this durable confirmation claim; never retry an uncertain call.
                if (status == 43)
                {
                    status = await client.SettleAsync(attempt, credential, callback, ct);
                }

                return status is 0 or 45
                    ? new(status, attempt.ConfirmationCandidateReferenceId, null, true, attempt.GatewayAmount)
                    : new(status);
            },
            (attempt, callback) => callback?.IsUnsuccessfulReturn(attempt) == true);
}
