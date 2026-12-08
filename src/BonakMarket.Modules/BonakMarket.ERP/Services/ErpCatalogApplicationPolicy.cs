using BonakMarket.ERP.Contracts;

namespace BonakMarket.ERP.Services;

/// <summary>Fail-closed mapping and arithmetic for verified catalog units.</summary>
public static class ErpCatalogApplicationPolicy
{
    /// <summary>Check that an enabled policy has explicit source and native unit mappings.</summary>
    public static void Validate(ErpCatalogApplicationSettings settings)
    {
        if (settings == null)
            throw new ErpIntegrationException("invalid_catalog_application_settings");
        if (!settings.EnablePublicPriceSync && !settings.EnableDraftStockSync && !settings.EnableLiveStockSync)
            return;

        ValidateUnitMapping(settings);

        if (settings.EnablePublicPriceSync &&
            (!settings.PublicPricePerSmallestUnitVerified || !settings.PublicPriceIncludesTax.HasValue))
            throw new ErpIntegrationException("catalog_price_basis_unverified");

        if ((settings.EnableDraftStockSync || settings.EnableLiveStockSync) &&
            (!settings.StockInSmallestUnitVerified || settings.StockWarehouseId is not >= 0 ||
                settings.MaxSnapshotAgeMinutes is < 1 or > 10080))
            throw new ErpIntegrationException("catalog_stock_basis_unverified");
    }

    /// <summary>Validate explicit quantity mappings without enabling any catalog write.</summary>
    public static void ValidateUnitMapping(ErpCatalogApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.NativeSmallestUnitId is not > 0 || !ValidName(settings.ErpSmallestUnitName) ||
            (settings.NativePackUnitId.HasValue != (settings.ErpPackUnitName != null)) ||
            (settings.NativePackUnitId.HasValue && (settings.NativePackUnitId <= 0 ||
                settings.NativePackUnitId == settings.NativeSmallestUnitId || !ValidName(settings.ErpPackUnitName) ||
                string.Equals(settings.ErpSmallestUnitName, settings.ErpPackUnitName, StringComparison.Ordinal))))
            throw new ErpIntegrationException("catalog_unit_mapping_unverified");
    }

    /// <summary>Get the number of ERP smallest units in the explicitly mapped native sale unit.</summary>
    public static decimal? UnitsPerSaleUnit(ErpCatalogApplicationSettings settings, ErpProduct source, int? nativeUnitId)
    {
        if (!nativeUnitId.HasValue || !string.Equals(source.UnitName, settings.ErpSmallestUnitName, StringComparison.Ordinal))
            return null;
        if (nativeUnitId == settings.NativeSmallestUnitId)
            return 1m;
        if (nativeUnitId == settings.NativePackUnitId &&
            string.Equals(source.PackUnitName, settings.ErpPackUnitName, StringComparison.Ordinal) &&
            source.UnitsPerPack is > 0 and <= int.MaxValue &&
            decimal.Truncate(source.UnitsPerPack.Value) == source.UnitsPerPack.Value)
            return source.UnitsPerPack.Value;
        return null;
    }

    /// <summary>Return a representable IRR base price, never a customer-specific contract price.</summary>
    public static decimal? PublicPrice(ErpProduct source, decimal factor)
    {
        if (!source.ActiveForSale || factor <= 0 || source.SourcePriceCurrencyCode is not ("IRR" or "IRT") ||
            source.RialPrices?.SalePrice is not > 0m)
            return null;
        try
        {
            var amount = checked(source.RialPrices.SalePrice.Value * factor);
            return amount <= 999999999999.9999m && decimal.Round(amount, 4) == amount ? amount : null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>Convert known smallest-unit availability to whole native sale units, never rounding up.</summary>
    public static int? DraftStock(ErpProduct source, ErpStock stock, decimal factor)
    {
        if (!source.ActiveForSale || !source.ActiveForStock || stock.IsBatch || stock.AvailableQuantity < 0 ||
            factor < 1 || (factor != 1 && stock.UnitsPerPack != source.UnitsPerPack))
            return null;
        var quantity = decimal.Floor(stock.AvailableQuantity / factor);
        return quantity <= int.MaxValue ? (int)quantity : null;
    }

    /// <summary>Choose a stock ceiling without ever restoring locally decremented quantities.</summary>
    public static int? LiveStockCeiling(ErpProduct source, ErpStock stock, decimal factor, int localQuantity)
    {
        var available = DraftStock(source, stock, factor);
        return available.HasValue && available.Value < localQuantity ? available.Value : null;
    }

    private static bool ValidName(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 100 && !value.Any(char.IsControl);
}
