using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Bounded read-only retry policy. Business and configuration failures require intervention.</summary>
internal static class ErpCustomerRetryPolicy
{
    internal const int MaxAttempts = 6; // Initial attempt plus five automatic retries.

    internal static bool RequiresReconciliation(ErpCustomerSyncStatus status)
        => status is ErpCustomerSyncStatus.RequiresReview or ErpCustomerSyncStatus.PendingCreation;
    internal static bool IsTransient(string code) => code is
        "timeout" or "transport_error" or "http_408" or "http_429" or
        "http_500" or "http_502" or "http_503" or "http_504";

    internal static DateTime? NextAttemptUtc(int attempts, string code, DateTime now)
        => attempts < MaxAttempts && IsTransient(code)
            ? now.AddMinutes(Math.Pow(2, attempts - 1))
            : null;

    // Fixed safe codes only; never persist external exception messages or response bodies.
    internal static string SafeCode(Exception ex)
        => ex is ErpIntegrationException erp && !string.IsNullOrEmpty(erp.Code) &&
           erp.Code.Length <= 100 && erp.Code.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')
            ? erp.Code : ex is OperationCanceledException ? "cancelled" : "customer_lookup_failed";
}
