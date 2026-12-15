#nullable enable

namespace BonakMarket.Core.Checkout.Payment;

/// <summary>Stable provider identities whose native refund bookkeeping requires the financial workflow guard.</summary>
public static class ManagedOnlinePaymentMethods
{
    public const string PardakhtNovin = "Payments.PardakhtNovin";
    public const string Zarinpal = "Payments.Zarinpal";
    public const string Behpardakht = "Payments.Behpardakht";

    /// <summary>Determines whether an order uses one of the managed online providers.</summary>
    public static bool Contains(string? systemName)
        => systemName is PardakhtNovin or Zarinpal or Behpardakht;
}
