using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.Zarinpal;

/// <summary>Resolves the immutable credential configuration of an existing intent.</summary>
internal sealed class ZarinpalCredentialResolver(
    ZarinpalConfigurationService configurations, IDataProtectionProvider protection)
{
    internal Task<string> ResolveAsync(PaymentAttempt attempt, CancellationToken ct)
        => configurations.CredentialStore.ResolveAsync(attempt, ct);
}
