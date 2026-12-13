using BonakMarket.Core.Localization;
using System.Text.RegularExpressions;

namespace BonakMarket.Messaging.Services;

/// <summary>Localizes safe message history codes for the admin view only.</summary>
public static class MessageDiagnosticMessages
{
    /// <summary>Describes a stored processing error without echoing unknown diagnostic data.</summary>
    public static string Error(Localizer localize, string code)
        => Describe(localize, "Errors.", code, "Errors.Unknown");

    /// <summary>Describes a stored history action.</summary>
    public static string Action(Localizer localize, string code)
        => Describe(localize, "History.Action.", code, "History.Unknown");

    /// <summary>Describes a stored history outcome.</summary>
    public static string Outcome(Localizer localize, string code)
        => Describe(localize, "History.Outcome.", code, "History.Unknown");

    private static string Describe(Localizer localize, string prefix, string code, string fallback)
    {
        if (string.IsNullOrEmpty(code))
            return string.Empty;

        if (code.Length <= 100 && Regex.IsMatch(code, "^[a-z0-9_]+$"))
        {
            var message = localize("Plugins.Messaging." + prefix + code);
            if (!message.IsResourceNotFound)
                return message.ToString();
        }

        return localize("Plugins.Messaging." + fallback).ToString();
    }
}
