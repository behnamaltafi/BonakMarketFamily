using System;
using System.Collections.Generic;
using Microsoft.Extensions.Primitives;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Reads exactly one value for each required callback field; never merges transports.</summary>
internal static class PaymentCallbackFields
{
    internal static bool TryRead(IEnumerable<KeyValuePair<string, StringValues>> fields,
        string[] required, out Dictionary<string, string> values)
    {
        values = new(StringComparer.OrdinalIgnoreCase);
        if (fields == null)
        {
            return false;
        }

        var names = new HashSet<string>(required, StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            if (!names.Contains(field.Key))
            {
                continue;
            }

            if (field.Value.Count != 1 || string.IsNullOrEmpty(field.Value[0]) ||
                field.Value[0].Length > 256 || !values.TryAdd(field.Key, field.Value[0]))
            {
                values.Clear();
                return false;
            }
        }

        if (values.Count != names.Count)
        {
            values.Clear();
            return false;
        }
        return true;
    }
}
