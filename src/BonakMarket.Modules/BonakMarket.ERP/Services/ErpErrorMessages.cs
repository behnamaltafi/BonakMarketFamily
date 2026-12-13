using BonakMarket.Core.Localization;
using System.Text.RegularExpressions;

namespace BonakMarket.ERP.Services;

/// <summary>Resolves existing ERP diagnostic codes to localized admin display text.</summary>
public static class ErpErrorMessages
{
    /// <summary>Leaves stored diagnostic codes unchanged and never displays unknown provider text.</summary>
    public static string Describe(Localizer localize, string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return string.Empty;

        if (code.Length <= 100 && Regex.IsMatch(code, "^[a-z0-9_]+$"))
        {
            var message = localize("Plugins.ERP.Errors." + code);
            if (!message.IsResourceNotFound)
                return message.ToString();
        }

        return localize("Plugins.ERP.Errors.operation_failed").ToString();
    }
}
