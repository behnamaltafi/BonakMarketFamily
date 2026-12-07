namespace BonakMarket.StorefrontApi.Services;

internal static class WholesaleCardMetadata
{
    internal static int? PackageSize(decimal value) =>
        value > 0m && value <= int.MaxValue && value == decimal.Truncate(value) ? (int)value : null;

    // Gross resale margin is a display estimate, not the merchant's product cost or a checkout price.
    // Both input amounts come from the native calculation for the same sale unit and tax basis.
    internal static decimal? ProfitMarginPercentage(decimal? retailPrice, decimal finalPrice) =>
        retailPrice is > 0m && finalPrice >= 0m
            ? Math.Round((retailPrice.Value - finalPrice) / retailPrice.Value * 100m, 2)
            : null;

    // Never infer that the sale unit is a carton from minimum quantity, quantity step or package metadata alone.
    // This is a reference display calculation, not a cart price or a new price source.
    internal static decimal? ConsumerPricePerItem(decimal retailPrice, int? unitsPerPackage, int? saleUnitId, int packageUnitId) =>
        retailPrice > 0m && unitsPerPackage is > 0 && packageUnitId > 0 && saleUnitId == packageUnitId
            ? retailPrice / unitsPerPackage.Value : null;
}
