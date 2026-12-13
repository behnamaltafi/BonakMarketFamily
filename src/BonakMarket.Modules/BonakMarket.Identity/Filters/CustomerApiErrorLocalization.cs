using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BonakMarket.Identity.Filters;

/// <summary>Reads customer error messages from the module's Persian locale catalog.</summary>
internal static class CustomerApiErrorLocalization
{
    private const string ResourceName = "BonakMarket.Identity.CustomerApiResources.fa-ir.xml";
    private const string Prefix = "ApiErrors.";
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Messages = new(LoadMessages);
    private static readonly Regex Range = new(@"^The field .+ must be between (-?\d+(?:\.\d+)?) and (-?\d+(?:\.\d+)?)\.?$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(50));
    private static readonly Regex MaxLength = new(@"^The field .+ must be a string or array type with a maximum length of (\d+)\.?$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(50));
    private static readonly Regex MinLength = new(@"^The field .+ must be a string or array type with a minimum length of (\d+)\.?$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(50));

    internal static string Message(string code)
        => code != null && Messages.Value.TryGetValue(code, out var value) ? value : Messages.Value["request_failed"];

    internal static bool IsKnownCode(string code)
        => code != null && Messages.Value.ContainsKey(code);

    internal static string ValidationMessage(string message)
    {
        if (message != null && Messages.Value.TryGetValue(message, out var localized))
            return localized;

        if (string.IsNullOrWhiteSpace(message) || message.Length > 512)
            return Message("invalid_value");

        if (message.StartsWith("The ", StringComparison.Ordinal) && message.EndsWith(" field is required.", StringComparison.Ordinal))
            return Message("required");

        foreach (var (pattern, key) in new[] { (Range, "validation_range"), (MaxLength, "validation_max_length"), (MinLength, "validation_min_length") })
        {
            var match = pattern.Match(message);
            if (match.Success)
            {
                return string.Format(CultureInfo.InvariantCulture, Message(key), Enumerable.Range(1, match.Groups.Count - 1).Select(i => (object)match.Groups[i].Value).ToArray());
            }
        }

        // Do not echo model binder input, provider errors or exception messages.
        return Message("invalid_value");
    }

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
