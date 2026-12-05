using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.Behpardakht;

/// <summary>Resolves only the exact original terminal configuration of an attempt.</summary>
internal sealed class BehpardakhtCredentialResolver(
    BehpardakhtConfigurationService configurations, IDataProtectionProvider protection)
{
    internal async Task<BehpardakhtCredentials> ResolveAsync(PaymentAttempt attempt, CancellationToken ct)
        => BehpardakhtCredentialProtection.Parse(await configurations.CredentialStore.ResolveAsync(attempt, ct))
            ?? throw new InvalidOperationException("Invalid terminal configuration.");
}
