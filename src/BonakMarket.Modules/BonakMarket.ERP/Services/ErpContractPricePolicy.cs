using System.Globalization;
using BonakMarket.ERP.Contracts;

namespace BonakMarket.ERP.Services;

/// <summary>Resolves only verified exact-customer rates; never guesses ERP precedence.</summary>
public static class ErpContractPricePolicy
{
    /// <summary>Enabled pricing requires a verified wire basis and explicit native fallback approval.</summary>
    public static void Validate(ErpContractPricingSettings policy, ErpCatalogApplicationSettings units, string currencyCode)
    {
        if (policy == null)
            throw new ErpIntegrationException("erp_contract_price_policy_invalid");
        if (!policy.Enabled)
            return;
        ErpCatalogApplicationPolicy.ValidateUnitMapping(units);
        if (!policy.SemanticsVerified || !policy.NativeFallbackApproved || policy.StoreId is not > 0 ||
            !policy.IncludesTax.HasValue || currencyCode is not ("IRR" or "IRT") ||
            policy.DateCalendar is not ("Persian" or "Gregorian") || policy.MaxAgeMinutes is < 1 or > 10080 ||
            units.MaxSnapshotAgeMinutes is < 1 or > 10080 ||
            string.IsNullOrWhiteSpace(policy.BusinessTimeZone))
            throw new ErpIntegrationException("erp_contract_price_policy_unverified");
        _ = BusinessDate(policy, DateTime.UtcNow);
    }

    internal static DateOnly BusinessDate(ErpContractPricingSettings policy, DateTime utc)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(policy.BusinessTimeZone);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            throw new ErpIntegrationException("erp_contract_price_timezone_invalid");
        }
    }

    internal static ErpContractRate Project(ErpPrice row, ErpContractPricingSettings policy)
    {
        bool Unrestricted(string value) => string.IsNullOrEmpty(value) || value == "0";
        var scopes = new[] { row.DistributionId, row.CustomerCategoryId, row.CustomerActivityId, row.CustomerLevelId,
            row.PaymentTypeId, row.PaymentUsanceId, row.OrderTypeId, row.StateId, row.CountyId, row.AreaId,
            row.MainCustomerTypeId, row.SubCustomerTypeId };
        return new(row.ExternalId, Unrestricted(row.CustomerId) ? null : row.CustomerId,
            scopes.Any(x => !Unrestricted(x)), ParseDate(row.StartDate, policy.DateCalendar),
            ParseDate(row.EndDate, policy.DateCalendar),
            row.SourcePriceCurrencyCode is "IRR" or "IRT" ? row.RialPrices?.SalePrice : null);
    }

    internal static DateOnly? ParseDate(string value, string calendar)
    {
        // Both limits must be present. No inference of indefinite validity or date calendar.
        if (value == null || value.Length != 10 || value[4] != value[7] ||
            value[4] is not ('/' or '-') || value.Where((_, i) => i != 4 && i != 7).Any(x => !char.IsAsciiDigit(x)))
            return null;
        var normalized = value.Replace('-', '/');
        if (calendar == "Gregorian")
            return DateOnly.TryParseExact(normalized, "yyyy/MM/dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var gregorian) ? gregorian : null;
        if (calendar != "Persian")
            return null;
        try
        {
            var p = new PersianCalendar();
            return DateOnly.FromDateTime(p.ToDateTime(int.Parse(normalized[..4], CultureInfo.InvariantCulture),
                int.Parse(normalized.Substring(5, 2), CultureInfo.InvariantCulture),
                int.Parse(normalized.Substring(8, 2), CultureInfo.InvariantCulture), 0, 0, 0, 0));
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    internal static decimal? Resolve(IReadOnlyList<ErpContractRate> rates, string customerId, DateOnly date, decimal factor)
    {
        if (!int.TryParse(customerId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            id <= 0 || id.ToString(CultureInfo.InvariantCulture) != customerId || factor < 1m ||
            rates == null || rates.Count > 1000)
            return null;
        ErpContractRate selected = null;
        foreach (var rate in rates)
        {
            if (rate == null) return null;
            if (rate.CustomerId != null && rate.CustomerId != customerId)
                continue;
            // Pure public rows never compete with exact customer rates under the approved policy.
            if (rate.CustomerId == null && !rate.OtherScopes)
                continue;
            if (!rate.From.HasValue || !rate.Through.HasValue || rate.From > rate.Through)
                return null;
            if (date < rate.From || date > rate.Through)
                continue;
            // A contextual price could apply; no group, region, payment or rate-code priority is inferred.
            if (rate.OtherScopes || selected != null || rate.RialAmount is not > 0m)
                return null;
            selected = rate;
        }
        if (selected == null)
            return null;
        try
        {
            var amount = checked(selected.RialAmount.Value * factor);
            return amount <= 999999999999.9999m && decimal.Round(amount, 4) == amount ? amount : null;
        }
        catch (OverflowException) { return null; }
    }
}
