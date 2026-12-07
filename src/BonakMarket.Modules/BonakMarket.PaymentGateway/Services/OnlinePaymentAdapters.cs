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
        => new(
            SystemName: PardakhtNovinProvider.SystemName,
            Credentials: settings.CredentialStore,
            ResolveCredential: settings.CredentialStore.ResolveAsync,
            Request: async (attempt, pin, callback, ct) =>
            {
                var response = await client.RequestAsync(attempt, pin, callback, ct);
                return response.HasToken ? new(response.Token, new(response.RedirectUrl)) : null;
            },
            Correlate: (attempt, token) => (PardakhtNovinClient.IsSafeToken(token) &&
                PardakhtNovinClient.IsSafeToken(attempt.Authority) &&
                CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(attempt.Authority),
                    Encoding.UTF8.GetBytes(token)), null),
            Confirm: async (attempt, pin, _, ct) =>
            {
                var response = await client.ConfirmAsync(attempt, pin, ct);
                return new(response.BankStatus, response.ReferenceId, response.ReportedAmount,
                    response.HasMatchingConfirmation);
            });

    internal static OnlinePaymentAdapter<string, ZarinpalCallbackInput> Zarinpal(
        ZarinpalConfigurationService settings, ZarinpalClient client)
        => new(
            SystemName: ZarinpalProvider.SystemName,
            Credentials: settings.CredentialStore,
            ResolveCredential: settings.CredentialStore.ResolveAsync,
            Request: async (attempt, merchant, callback, ct) =>
            {
                var response = await client.RequestAsync(attempt, merchant, callback, ct);
                return response.Authority != null && response.RedirectUrl != null
                    ? new(response.Authority, new(response.RedirectUrl)) : null;
            },
            Correlate: (attempt, callback) => (callback?.TryMatch(attempt) == true, null),
            Confirm: async (attempt, merchant, _, ct) =>
            {
                var response = await client.VerifyAsync(attempt, merchant, ct);
                return new(response.Status, response.ReferenceId, null, response.HasMatchingReference);
            },
            IsUnsuccessfulBrowserReturn: (attempt, callback) => callback?.IsUnsuccessfulReturn(attempt) == true);

    internal static OnlinePaymentAdapter<BehpardakhtCredentials, BehpardakhtCallbackInput> Behpardakht(
        BehpardakhtConfigurationService settings, BehpardakhtClient client)
        => new(
            SystemName: BehpardakhtProvider.SystemName,
            Credentials: settings.CredentialStore,
            ResolveCredential: async (attempt, ct) => BehpardakhtCredentialProtection.Parse(await settings.CredentialStore.ResolveAsync(attempt, ct))
                ?? throw new InvalidOperationException("Invalid terminal configuration."),
            Request: async (attempt, credential, callback, ct) =>
            {
                var response = await client.RequestAsync(attempt, credential, callback, DateTimeOffset.UtcNow, ct);
                return response.RefId != null
                    ? new(response.RefId, new(BehpardakhtSaleResult.PaymentFormAction, response.RefId)) : null;
            },
            Correlate: (attempt, callback) => callback != null && callback.TryMatch(attempt, out long reference)
                ? (true, reference.ToString(CultureInfo.InvariantCulture)) : (false, null),
            Confirm: async (attempt, credential, callback, ct) =>
            {
                var status = await client.VerifySettleAsync(attempt, credential, callback, ct);
                // The SOAP code does not echo the amount or reference. Preserve the code
                // separately from the untrusted callback candidate; never promote it.
                return new(status);
            },
            IsUnsuccessfulBrowserReturn: (attempt, callback) => callback?.IsUnsuccessfulReturn(attempt) == true);
}
