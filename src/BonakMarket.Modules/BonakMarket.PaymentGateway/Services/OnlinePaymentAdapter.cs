using System;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Small provider-specific wire and credential boundary for one shared durable workflow.</summary>
internal sealed record OnlinePaymentAdapter<TCredential, TCallback>(
    string SystemName,
    MerchantCredentialStore Credentials,
    Func<PaymentAttempt, CancellationToken, Task<TCredential>> ResolveCredential,
    Func<PaymentAttempt, TCredential, Uri, CancellationToken, Task<OnlinePaymentSaleObservation>> Request,
    Func<PaymentAttempt, TCallback, (bool Matches, string CandidateReference)> Correlate,
    Func<PaymentAttempt, TCredential, TCallback, CancellationToken, Task<OnlinePaymentConfirmationObservation>> Confirm,
    Func<PaymentAttempt, TCallback, bool> IsUnsuccessfulBrowserReturn = null);
