using System.Globalization;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Providers.Varanegar;

internal static class VaranegarSalesWriteValidation
{
    internal static void Require(bool condition, string code)
    {
        if (!condition)
            throw new ErpIntegrationException(code);
    }

    internal static void Positive(int? value, bool required = true)
        => Require(value > 0 || (!required && value == null), "invalid_external_id");

    internal static void Text(string value, int maxLength, bool required = true)
        => Require((!required && value == null) ||
            (!string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && !value.Any(char.IsControl)), "invalid_sales_text");

    internal static void Money(decimal? value, bool required = false)
        => Require((!required && value == null) || value is >= 0 and <= 999999999999m, "invalid_sales_amount");

    internal static string PersianDate(DateOnly date)
    {
        try
        {
            var calendar = new PersianCalendar();
            var value = date.ToDateTime(TimeOnly.MinValue);
            return string.Create(CultureInfo.InvariantCulture,
                $"{calendar.GetYear(value):0000}/{calendar.GetMonth(value):00}/{calendar.GetDayOfMonth(value):00}");
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ErpIntegrationException("invalid_sales_date");
        }
    }

    internal static void Currency(string configured, string supplied)
        => Require(configured is "IRR" or "IRT" && string.Equals(configured, supplied, StringComparison.Ordinal),
            "sales_currency_unverified");
}
