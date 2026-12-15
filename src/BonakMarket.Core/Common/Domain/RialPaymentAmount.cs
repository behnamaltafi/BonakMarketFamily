#nullable enable

namespace BonakMarket.Core.Common;

/// <summary>Validates an exact positive whole-rial amount representable by the payment ledger.</summary>
public static class RialPaymentAmount
{
    /// <summary>Checks the accounting denomination and exact integer range without rounding.</summary>
    public static bool IsValid(decimal amount, string? currencyCode)
        => currencyCode == "IRR" && amount > 0 && amount <= long.MaxValue && amount == decimal.Truncate(amount);
}
