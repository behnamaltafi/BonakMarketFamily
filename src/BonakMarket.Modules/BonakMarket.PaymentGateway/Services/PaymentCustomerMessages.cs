using System.Xml.Linq;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Reads customer-safe Persian messages from the existing module locale catalog,
/// including browser returns before the database or working language is available.</summary>
internal static class PaymentCustomerMessages
{
    private const string ResourceName = "BonakMarket.PaymentGateway.CustomerResources.fa-ir.xml";
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Messages = new(LoadMessages);

    internal static string ReturnMessage => Messages.Value["Callback.ReturnMessage"];

    internal static string AttemptMessage(string status, bool requiresReconciliation, bool isOrderPaid)
    {
        if (isOrderPaid)
            return null;

        var key = requiresReconciliation ? "Customer.PaymentPendingReview" : status switch
        {
            "failed" => "Customer.PaymentFailed",
            "cancelled" => "Customer.PaymentCancelled",
            "expired" => "Customer.PaymentExpired",
            "unknown" => "Customer.PaymentPendingReview",
            _ => null
        };
        return key == null ? null : Messages.Value[key];
    }

    private static IReadOnlyDictionary<string, string> LoadMessages()
    {
        using var stream = typeof(PaymentCustomerMessages).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The payment customer locale catalog is missing.");
        return XDocument.Load(stream).Root.Elements("LocaleResource")
            .Where(x => (string)x.Attribute("Name") == "Callback.ReturnMessage" ||
                ((string)x.Attribute("Name"))?.StartsWith("Customer.", StringComparison.Ordinal) == true)
            .ToDictionary(x => (string)x.Attribute("Name"), x => (string)x.Element("Value"), StringComparer.Ordinal);
    }
}
