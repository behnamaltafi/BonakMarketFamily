using System.Collections.Frozen;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace BonakMarket.Identity.CustomerApi;

/// <summary>Reads the module's public error texts even before WorkContext or a database is available.</summary>
internal static class CustomerErrorMessages
{
    private const string Prefix = "ApiErrors.";
    private static readonly Lazy<FrozenDictionary<string, string>> English = new(() => Read("en-us"));
    private static readonly Lazy<FrozenDictionary<string, string>> Persian = new(() => Read("fa-ir"));

    internal static IEnumerable<string> Codes => English.Value.Keys.Order(StringComparer.Ordinal);

    internal static bool IsKnown(string code) => code != null && English.Value.ContainsKey(code);

    internal static string Get(string code, bool persian)
    {
        var messages = persian ? Persian.Value : English.Value;
        return messages.TryGetValue(code, out string text) ? text : messages["request_failed"];
    }

    internal static bool UsePersian(HttpRequest request)
    {
        const bool fallback = true; // Persian is the customer API default, including before WorkContext is initialized.
        if (!StringWithQualityHeaderValue.TryParseList(request.Headers.AcceptLanguage, out var languages))
            return fallback;

        // A specific language takes precedence over a wildcard, including an explicit exclusion (q=0).
        double? fa = null, en = null, wildcard = null;
        bool? first = null;
        foreach (var language in languages.OrderByDescending(x => x.Quality ?? 1))
        {
            string tag = language.Value.Value;
            if (tag.Equals("fa", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("fa-", StringComparison.OrdinalIgnoreCase))
            {
                fa ??= language.Quality ?? 1;
                first ??= true;
            }
            else if (tag.Equals("en", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
            {
                en ??= language.Quality ?? 1;
                first ??= false;
            }
            else if (tag == "*")
            {
                wildcard ??= language.Quality ?? 1;
            }
        }

        double persianQuality = fa ?? wildcard ?? (en == 0 ? 1 : 0);
        double englishQuality = en ?? wildcard ?? (fa == 0 ? 1 : 0);
        if (persianQuality != englishQuality)
            return persianQuality > englishQuality;

        return persianQuality > 0 && first.HasValue ? first.Value : fallback;
    }

    private static FrozenDictionary<string, string> Read(string culture)
    {
        using var stream = typeof(CustomerErrorMessages).Assembly.GetManifestResourceStream($"CustomerApi.resources.{culture}.xml");
        return XDocument.Load(stream).Root.Elements("LocaleResource")
            .Where(x => ((string)x.Attribute("Name"))?.StartsWith(Prefix, StringComparison.Ordinal) == true)
            .ToFrozenDictionary(x => x.Attribute("Name").Value[Prefix.Length..], x => x.Element("Value").Value, StringComparer.Ordinal);
    }
}
