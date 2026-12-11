using System.Globalization;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Providers.Varanegar;

public sealed class VaranegarProvider(VaranegarODataClient odata, ErpEndpointPolicy endpoints) :
    IErpProductProvider, IErpPriceProvider, IErpInventoryProvider, IErpCategoryProvider, IErpWarehouseProvider, IErpProviderConfiguration, IErpContractPriceProvider
{
    public string SystemName => "Varanegar";
    public string DefaultSettingsJson => ErpSettingsJson.Write(new VaranegarSettings());
    public void Validate(ErpConnection c)
    {
        var s = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        VaranegarPriceCurrency.Validate(s.PriceCurrencyCode);
        ErpCatalogApplicationPolicy.Validate(s.CatalogApplication);
        ErpContractPricePolicy.Validate(s.ContractPricing, s.CatalogApplication, s.PriceCurrencyCode);
        if (s.CatalogApplication.EnablePublicPriceSync && s.PriceCurrencyCode is not ("IRR" or "IRT"))
            throw new ErpIntegrationException("catalog_price_basis_unverified");
        var root = endpoints.ValidateBase(c.BaseUrl);
        var prefix = s.ODataPrefix?.Trim('/');
        foreach (var path in new[] { s.ProductsPath, s.PricesPath, s.InventoryPath, s.CategoriesPath, s.WarehousesPath, s.CustomersPath, s.OrdersPath, s.InvoicesPath, s.InvoiceDetailsPath, s.ReturnedInvoicesPath, s.ReceiptsPath, s.SettlementsPath, s.DistributionsPath })
        {
            endpoints.Relative(root, path);
            endpoints.Relative(root, string.IsNullOrEmpty(prefix) ? path : prefix + "/" + path.TrimStart('/'));
        }
        endpoints.Relative(root, s.CustomerWritePath);
        foreach (var path in new[] { s.OrderWritePath, s.OrderCancelPath, s.OrderPreviewPath, s.ReceiptWritePath, s.SettlementWritePath, s.DistributionWritePath, s.DistributionExitReportPath, s.StockExitPath })
            endpoints.Relative(root, path);
        if (s.SalesCurrencyCode != null && s.SalesCurrencyCode is not ("IRR" or "IRT"))
            throw new ErpIntegrationException("invalid_sales_currency_code");
        if (s.EnableReceiptWrites && s.SalesCurrencyCode == null)
            throw new ErpIntegrationException("sales_currency_unverified");
    }

    public async Task<ErpPage<ErpProduct>> GetProductsAsync(ErpConnection c, int skip, int take, CancellationToken ct)
    {
        var settings = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        var code = VaranegarPriceCurrency.Validate(settings.PriceCurrencyCode);
        var rows = await odata.ReadAsync<ProductRow>(c, settings.ProductsPath, skip, take, ct);
        return new(rows.Select(x => new ErpProduct(Id(x.Id), Required(x.GoodsCode), Required(x.GoodsName),
            Flag(x.NoSaleFlag), Flag(x.NoStockFlag), OptionalId(x.BrandRef), x.BrandName,
            OptionalId(x.ManufacturerRef), x.ManufacturerName, OptionalId(x.GoodsGroupRef),
            x.UnitName, x.PackUnitName, x.CartonType, x.DefaultBarcode ?? x.Barcode1, x.GTIN,
            ValidPrice(x.SalePrice), ValidPrice(x.UserPrice), ValidPrice(x.ManufacturerPrice), x.Tax, x.Charge, x.ModifiedDate)
        {
            SourcePriceCurrencyCode = code,
            RialPrices = VaranegarPriceCurrency.Normalize(code, x.SalePrice, x.UserPrice, x.ManufacturerPrice)
        }).ToArray());
    }

    public async Task<ErpPage<ErpPrice>> GetPricesAsync(ErpConnection c, int skip, int take, CancellationToken ct)
    {
        var settings = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        var code = VaranegarPriceCurrency.Validate(settings.PriceCurrencyCode);
        var rows = await odata.ReadAsync<PriceRow>(c, settings.PricesPath, skip, take, ct);
        return new(rows.Select(x => MapPrice(x, code)).ToArray());
    }

    /// <inheritdoc />
    public ErpContractPricingSettings GetContractPricingSettings(ErpConnection c)
    {
        if (!c.Enabled) throw new ErpIntegrationException("connection_disabled");
        var settings = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        ErpContractPricePolicy.Validate(settings.ContractPricing, settings.CatalogApplication, settings.PriceCurrencyCode);
        return settings.ContractPricing;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ErpPrice>> GetProductPricesAsync(ErpConnection c, string productId, CancellationToken ct)
    {
        if (!GetContractPricingSettings(c).Enabled || !int.TryParse(productId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            id <= 0 || id.ToString(CultureInfo.InvariantCulture) != productId)
            throw new ErpIntegrationException("erp_contract_price_policy_unverified");
        var settings = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        var code = VaranegarPriceCurrency.Validate(settings.PriceCurrencyCode);
        var rates = new List<ErpPrice>();
        var seen = new HashSet<int>();
        var filter = "GoodsRef eq " + productId;
        for (var skip = 0; skip <= 1000; skip += 100)
        {
            var rows = await odata.ReadAsync<PriceRow>(c, settings.PricesPath, skip, 100, "Id", filter, ct, requireSamePath: true);
            foreach (var row in rows)
            {
                if (row.GoodsRef != id || row.Id is not > 0 || !seen.Add(row.Id.Value))
                    throw new ErpIntegrationException("erp_contract_price_feed_invalid");
                if (rates.Count == 1000)
                    throw new ErpIntegrationException("erp_contract_price_limit");
                rates.Add(MapPrice(row, code));
            }
            if (rows.Count < 100) return rates;
        }
        throw new ErpIntegrationException("erp_contract_price_limit");
    }

    private static ErpPrice MapPrice(PriceRow x, string code)
        => new ErpPrice(Id(x.Id), Id(x.GoodsRef), ValidPrice(x.SalePrice),
            ValidPrice(x.UserPrice), ValidPrice(x.ManufacturerPrice), x.StartDate, x.EndDate,
            OptionalId(x.DCRef), OptionalId(x.CustRef), OptionalId(x.CustCtgrRef), OptionalId(x.CustActRef),
            OptionalId(x.CustLevelRef), OptionalId(x.PaymentTypeRef), OptionalId(x.PaymentUsanceRef),
            OptionalId(x.OrderTypeRef), OptionalId(x.StateRef), OptionalId(x.CountyRef), OptionalId(x.AreaRef),
            OptionalId(x.MainCustTypeRef), OptionalId(x.SubCustTypeRef), x.Code)
        {
            SourcePriceCurrencyCode = code,
            RialPrices = VaranegarPriceCurrency.Normalize(code, x.SalePrice, x.UserPrice, x.ManufacturerPrice)
        };

    public async Task<ErpPage<ErpStock>> GetInventoryAsync(ErpConnection c, int skip, int take, CancellationToken ct)
    {
        var settings = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        var code = VaranegarPriceCurrency.Validate(settings.PriceCurrencyCode);
        var rows = await odata.ReadAsync<StockRow>(c, settings.InventoryPath, skip, take, ct);
        return new(rows.Select(x => MapStock(x, code)).ToArray());
    }

    /// <inheritdoc />
    public ErpCatalogApplicationSettings GetApplicationSettings(ErpConnection c)
    {
        if (!c.Enabled) throw new ErpIntegrationException("connection_disabled");
        var settings = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        ErpCatalogApplicationPolicy.Validate(settings.CatalogApplication);
        if (settings.CatalogApplication.EnablePublicPriceSync && settings.PriceCurrencyCode is not ("IRR" or "IRT"))
            throw new ErpIntegrationException("catalog_price_basis_unverified");
        return settings.CatalogApplication;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ErpStock>> GetStockForProductsAsync(ErpConnection c, IReadOnlyList<string> productIds, int warehouseId, CancellationToken ct)
    {
        if (warehouseId < 0 || productIds == null || productIds.Count is < 1 or > 100 ||
            productIds.Distinct(StringComparer.Ordinal).Count() != productIds.Count)
            throw new ErpIntegrationException("invalid_catalog_stock_scope");
        var settings = ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson);
        var code = VaranegarPriceCurrency.Validate(settings.PriceCurrencyCode);
        var ids = productIds.Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 &&
            id.ToString(CultureInfo.InvariantCulture) == x ? id : throw new ErpIntegrationException("invalid_external_id")).ToArray();
        var result = new List<ErpStock>();
        foreach (var chunk in ids.Chunk(20))
        {
            var filter = "StockDCRef eq " + warehouseId.ToString(CultureInfo.InvariantCulture) + " and (" +
                string.Join(" or ", chunk.Select(x => "GoodsRef eq " + x.ToString(CultureInfo.InvariantCulture))) + ")";
            var rows = await odata.ReadAsync<StockRow>(c, settings.InventoryPath, 0, 100, "Id", filter, ct, requireSamePath: true);
            // Do not infer uniqueness from a truncated result; never convert a missing row into zero.
            if (rows.Count == 100 || rows.Any(x => x.StockDCRef != warehouseId || !x.GoodsRef.HasValue || !chunk.Contains(x.GoodsRef.Value)) ||
                rows.Select(x => x.GoodsRef).Distinct().Count() != rows.Count)
                throw new ErpIntegrationException("ambiguous_catalog_stock");
            result.AddRange(rows.Select(x => MapStock(x, code)));
        }
        return result;
    }

    private static ErpStock MapStock(StockRow x, string code)
        => new ErpStock(Id(x.Id), Id(x.GoodsRef),
            x.StockDCRef is > 0 ? x.StockDCRef.Value.ToString(CultureInfo.InvariantCulture) : x.StockDCRef == 0 ? null : throw new ErpIntegrationException("invalid_warehouse"),
            x.OnHandQty ?? throw new ErpIntegrationException("missing_quantity"),
            x.CartonType, x.IsBatch ?? throw new ErpIntegrationException("missing_batch_flag"),
            ValidPrice(x.SalePrice), x.StockDCRef == 0)
        {
            SourcePriceCurrencyCode = code,
            RialPrices = VaranegarPriceCurrency.Normalize(code, x.SalePrice, null, null)
        };

    public async Task<ErpPage<ErpCategory>> GetCategoriesAsync(ErpConnection c, int skip, int take, CancellationToken ct)
        => new((await odata.ReadAsync<CategoryRow>(c, ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson).CategoriesPath, skip, take, ct))
            .Select(x => new ErpCategory(Id(x.Id), OptionalId(x.ParentId), Required(x.GoodsGroupName), x.GoodsGroupPath)).ToArray());

    public async Task<ErpPage<ErpWarehouse>> GetWarehousesAsync(ErpConnection c, int skip, int take, CancellationToken ct)
        => new((await odata.ReadAsync<WarehouseRow>(c, ErpSettingsJson.Read<VaranegarSettings>(c.ProviderSettingsJson).WarehousesPath, skip, take, ct))
            .Select(x => new ErpWarehouse(Id(x.Id), x.StockDCCode, Required(x.StockDCName), OptionalId(x.DCRef))).ToArray());

    private static string Required(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 400
        ? value : throw new ErpIntegrationException("invalid_required_text");
    private static string Id(int? value) => value is > 0 ? value.Value.ToString(CultureInfo.InvariantCulture)
        : throw new ErpIntegrationException("invalid_external_id");
    private static string OptionalId(int? value) => value?.ToString(CultureInfo.InvariantCulture);
    private static bool Flag(int? value) => value switch { 0 => true, 1 => false, _ => throw new ErpIntegrationException("invalid_activity_flag") };
    private static decimal? ValidPrice(decimal? value) => value is >= 0 ? value : null;
}
