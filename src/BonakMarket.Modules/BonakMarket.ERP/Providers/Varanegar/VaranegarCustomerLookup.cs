using System.Globalization;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Providers.Varanegar;

// Only fixed fields and validated literals are used to construct OData predicates.
internal static class VaranegarCustomerLookup
{
    internal static string Mobile(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 50)
            throw new ErpIntegrationException("invalid_customer_mobile");
        var digits = Digits(value, allowMobileSeparators: true);
        if (digits.StartsWith("+98", StringComparison.Ordinal)) digits = "0" + digits[3..];
        else if (digits.StartsWith("0098", StringComparison.Ordinal)) digits = "0" + digits[4..];
        else if (digits.StartsWith("98", StringComparison.Ordinal) && digits.Length == 12) digits = "0" + digits[2..];
        else if (digits.Length == 10 && digits[0] == '9') digits = "0" + digits;
        if (digits.Length != 11 || !digits.StartsWith("09", StringComparison.Ordinal) || digits.Any(c => c is < '0' or > '9'))
            throw new ErpIntegrationException("invalid_customer_mobile");
        return digits;
    }

    internal static string NationalCode(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 50)
            throw new ErpIntegrationException("invalid_customer_national_code");
        var digits = Digits(value.Trim(), allowMobileSeparators: false);
        if (digits.Length is not (10 or 11) || digits.Any(c => c is < '0' or > '9'))
            throw new ErpIntegrationException("invalid_customer_national_code");
        return digits;
    }

    internal static int CustomerId(string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            throw new ErpIntegrationException("invalid_external_id");
        return id;
    }

    internal static string MobileFilter(string canonical)
    {
        var local = canonical[1..];
        return "(" + string.Join(" or ", new[] { canonical, local, "+98" + local, "0098" + local, "98" + local }
            .Select(x => "Mobile eq '" + x + "'")) + ")";
    }

    internal static bool MatchesMobile(string candidate, string canonical)
    {
        try { return Mobile(candidate) == canonical; }
        catch (ErpIntegrationException) { return false; }
    }

    internal static bool MatchesNationalCode(string candidate, string canonical)
    {
        try { return NationalCode(candidate) == canonical; }
        catch (ErpIntegrationException) { return false; }
    }

    private static string Digits(string value, bool allowMobileSeparators)
    {
        var result = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is >= '\u06F0' and <= '\u06F9') result.Append((char)('0' + c - '\u06F0'));
            else if (c is >= '\u0660' and <= '\u0669') result.Append((char)('0' + c - '\u0660'));
            else if (allowMobileSeparators && (char.IsWhiteSpace(c) || c == '-')) continue;
            else result.Append(c);
        }
        return result.ToString();
    }
}
