using System.Collections.Frozen;
using System.Globalization;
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
        // Respect quality weights and consider only the languages supported by the customer API.
        if (StringWithQualityHeaderValue.TryParseList(request.Headers.AcceptLanguage, out var languages))
        {
            foreach (var language in languages.Where(x => x.Quality != 0).OrderByDescending(x => x.Quality ?? 1))
            {
                string tag = language.Value.Value;
                if (tag.Equals("fa", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("fa-", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (tag.Equals("en", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }

        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
    }

    private static FrozenDictionary<string, string> Read(string culture)
    {
        using var stream = typeof(CustomerErrorMessages).Assembly.GetManifestResourceStream($"CustomerApi.resources.{culture}.xml");
        return XDocument.Load(stream).Root.Elements("LocaleResource")
            .Where(x => ((string)x.Attribute("Name"))?.StartsWith(Prefix, StringComparison.Ordinal) == true)
            .ToFrozenDictionary(x => x.Attribute("Name").Value[Prefix.Length..], x => x.Element("Value").Value, StringComparer.Ordinal);
    }
}
