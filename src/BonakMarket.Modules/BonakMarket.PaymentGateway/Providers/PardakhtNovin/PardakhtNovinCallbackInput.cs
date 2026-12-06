using System;
using System.Collections.Generic;
using Microsoft.Extensions.Primitives;

namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

/// <summary>Provisional callback token parser. All other incoming fields are untrusted and ignored.</summary>
internal static class PardakhtNovinCallbackInput
{
    internal static bool TryReadToken(IEnumerable<KeyValuePair<string, StringValues>> fields, out string token)
    {
        token = null;
        if (fields == null)
        {
            return false;
        }

        bool found = false;
        foreach (var field in fields)
        {
            if (!string.Equals(field.Key, "Token", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Reject repeated values, aliases and parameter pollution even if values match.
            if (found || field.Value.Count != 1 || !PardakhtNovinClient.IsSafeToken(field.Value[0]))
            {
                token = null;
                return false;
            }

            found = true;
            token = field.Value[0];
        }

        return found;
    }
}
