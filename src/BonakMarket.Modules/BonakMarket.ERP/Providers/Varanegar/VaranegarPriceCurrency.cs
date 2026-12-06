using BonakMarket.Core.Common;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Providers.Varanegar;

// IRR and IRT are denominations of the same money, not a floating exchange rate.
// Do not use the shop's current working currency or normalize an unknown wire unit.
internal static class VaranegarPriceCurrency
{
    internal static string Validate(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        if (code is "IRR" or "IRT") return code;
        throw new ErpIntegrationException("invalid_price_currency_code");
    }

    internal static ErpRialPrices Normalize(string code, decimal? salePrice, decimal? consumerPrice, decimal? manufacturerPrice)
    {
        if (Validate(code) == null) return null;
        var rial = new Currency { Id = 1, CurrencyCode = "IRR", Rate = 1m };
        var source = code == "IRR" ? rial : new Currency { Id = 2, CurrencyCode = "IRT", Rate = 0.1m };

        decimal? Convert(decimal? amount)
        {
            if (amount is not >= 0m) return null;
            try
            {
                return new Money(amount.Value, source).ExchangeTo(rial, rial).Amount;
            }
            catch (OverflowException)
            {
                throw new ErpIntegrationException("price_currency_overflow");
            }
        }

        return new(Convert(salePrice), Convert(consumerPrice), Convert(manufacturerPrice));
    }
}
