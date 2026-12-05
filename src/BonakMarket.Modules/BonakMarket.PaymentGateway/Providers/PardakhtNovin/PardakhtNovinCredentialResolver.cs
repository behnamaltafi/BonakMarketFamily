using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using BonakMarket.PaymentGateway.Domain;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal sealed class PardakhtNovinCredentialResolver(
    PardakhtNovinConfigurationService configurations, IDataProtectionProvider protection)
{
    internal Task<string> ResolveAsync(PaymentAttempt attempt, CancellationToken ct = default)
        => configurations.CredentialStore.ResolveAsync(attempt, ct);
}
