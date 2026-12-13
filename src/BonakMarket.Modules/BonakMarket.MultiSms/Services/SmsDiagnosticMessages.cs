using System.Globalization;
using BonakMarket.Core.Localization;

namespace BonakMarket.MultiSms.Services;

/// <summary>Localizes the existing fixed, non-sensitive SMS diagnostic format for admin display.</summary>
public static class SmsDiagnosticMessages
{
    /// <summary>Translates safe categories and numeric provider details without echoing arbitrary text.</summary>
    public static string Describe(Localizer localize, string diagnostic)
    {
        if (string.IsNullOrEmpty(diagnostic))
            return string.Empty;

        var parts = diagnostic.Split("; ", StringSplitOptions.None);
        var category = parts[0] switch
        {
            "Cancelled" or "Timeout" or "Transport" or "ProviderRejected" or "ProviderUnconfirmed" or
                "Configuration" or "InvalidInput" => parts[0],
            _ => "Unknown"
        };
        var prefix = "Plugins.Sms.MultiSms.Diagnostic.";
        var messages = new List<string> { localize(prefix + category).ToString() };
        foreach (var part in parts.Skip(1))
        {
            var fields = part.Split('=', 2);
            if (fields.Length == 2 && int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                var key = fields[0] switch
                {
                    "HTTP" when value is >= 100 and <= 599 => "Http",
                    "Status" => "Status",
                    "Code" when value is >= -9999 and <= 9999 => "Code",
                    _ => null
                };
                if (key != null)
                    messages.Add(localize(prefix + key, value).ToString());
            }
            else if (Enum.TryParse<SmsFailureReason>(part, false, out var reason) &&
                reason != SmsFailureReason.None && Enum.IsDefined(reason) && part == reason.ToString())
            {
                messages.Add(localize(prefix + "Reason." + reason).ToString());
            }
        }

        return string.Join(" | ", messages);
    }
}
