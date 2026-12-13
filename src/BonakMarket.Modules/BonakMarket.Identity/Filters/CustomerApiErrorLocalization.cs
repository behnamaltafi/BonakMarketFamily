using System.Xml.Linq;

namespace BonakMarket.Identity.Filters;

/// <summary>Reads customer error messages from the module's Persian locale catalog.</summary>
internal static class CustomerApiErrorLocalization
{
    private const string ResourceName = "BonakMarket.Identity.CustomerApiResources.fa-ir.xml";
    private const string Prefix = "ApiErrors.";
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Messages = new(LoadMessages);
    internal static string Message(string code)
        => code != null && Messages.Value.TryGetValue(code, out var value) ? value : Messages.Value["request_failed"];

    internal static bool IsKnownCode(string code)
        => code != null && Messages.Value.ContainsKey(code);

    internal static string ValidationMessage(string message) => CustomerApiValidationLocalization.Translate(message);

    private static IReadOnlyDictionary<string, string> LoadMessages()
    {
        // The same XML is imported by native module localization and embedded so
        // early middleware and database-failure responses can still be translated.
        using var stream = typeof(CustomerApiErrorLocalization).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The customer API locale catalog is missing.");
        return XDocument.Load(stream).Root.Elements("LocaleResource")
            .Where(x => ((string)x.Attribute("Name"))?.StartsWith(Prefix, StringComparison.Ordinal) == true)
            .ToDictionary(x => ((string)x.Attribute("Name"))[Prefix.Length..], x => (string)x.Element("Value"), StringComparer.Ordinal);
    }
}
