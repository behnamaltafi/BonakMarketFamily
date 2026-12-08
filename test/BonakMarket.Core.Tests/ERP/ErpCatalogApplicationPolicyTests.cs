using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public class ErpCatalogApplicationPolicyTests
{
    private static ErpCatalogApplicationSettings Policy() => new()
    {
        EnablePublicPriceSync = true, EnableDraftStockSync = true,
        PublicPricePerSmallestUnitVerified = true, StockInSmallestUnitVerified = true,
        PublicPriceIncludesTax = false, NativeSmallestUnitId = 1, ErpSmallestUnitName = "unit",
        NativePackUnitId = 2, ErpPackUnitName = "pack", StockWarehouseId = 0
    };

    private static ErpProduct Product() => new("11", "011", "Product", true, true, null, null, null, null,
        null, "unit", "pack", 12, null, null, 100, null, null, null, null)
    {
        SourcePriceCurrencyCode = "IRT", RialPrices = new ErpRialPrices(1000, null, null)
    };

    [Test]
    public void Pack_price_uses_explicit_native_unit_and_normalized_rial_amount()
    {
        var policy = Policy();
        ErpCatalogApplicationPolicy.Validate(policy);
        var source = Product();
        Assert.That(ErpCatalogApplicationPolicy.UnitsPerSaleUnit(policy, source, 2), Is.EqualTo(12m));
        Assert.That(ErpCatalogApplicationPolicy.UnitsPerSaleUnit(policy, source, 1), Is.EqualTo(1m));
        Assert.That(ErpCatalogApplicationPolicy.UnitsPerSaleUnit(policy, source, null), Is.Null);
        Assert.That(ErpCatalogApplicationPolicy.PublicPrice(source, 12m), Is.EqualTo(12000m));
        Assert.That(ErpCatalogApplicationPolicy.PublicPrice(source with { SourcePriceCurrencyCode = null }, 12m), Is.Null);
    }

    [Test]
    public void Draft_stock_never_rounds_up_or_uses_batch_or_mismatched_pack()
    {
        var source = Product();
        var stock = new ErpStock("1", "11", null, 25.5m, 12, false, null, true);
        Assert.That(ErpCatalogApplicationPolicy.DraftStock(source, stock, 12m), Is.EqualTo(2));
        Assert.That(ErpCatalogApplicationPolicy.DraftStock(source, stock with { IsBatch = true }, 12m), Is.Null);
        Assert.That(ErpCatalogApplicationPolicy.DraftStock(source, stock with { UnitsPerPack = 6 }, 12m), Is.Null);
        Assert.That(ErpCatalogApplicationPolicy.DraftStock(source, stock with { AvailableQuantity = -1 }, 12m), Is.Null);
    }

    [Test]
    public void Enable_requires_verified_price_and_stock_basis()
    {
        var policy = Policy();
        policy.StockWarehouseId = null;
        Assert.That(Assert.Throws<ErpIntegrationException>(() => ErpCatalogApplicationPolicy.Validate(policy)).Code,
            Is.EqualTo("catalog_stock_basis_unverified"));
    }
    [Test]
    public void Live_stock_only_lowers_local_quantity_and_never_restores_reservations()
    {
        var source = Product();
        var stock = new ErpStock("1", "11", null, 25.5m, 12, false, null, true);
        Assert.That(ErpCatalogApplicationPolicy.LiveStockCeiling(source, stock, 12m, 7), Is.EqualTo(2));
        Assert.That(ErpCatalogApplicationPolicy.LiveStockCeiling(source, stock, 12m, 2), Is.Null);
        Assert.That(ErpCatalogApplicationPolicy.LiveStockCeiling(source, stock, 12m, 1), Is.Null);
        Assert.That(ErpCatalogApplicationPolicy.LiveStockCeiling(source, stock, 12m, -1), Is.Null);
        Assert.That(ErpCatalogApplicationPolicy.LiveStockCeiling(source, stock with { AvailableQuantity = 0 }, 12m, 2), Is.EqualTo(0));
        Assert.That(ErpCatalogApplicationPolicy.LiveStockCeiling(source, stock with { IsBatch = true }, 12m, 7), Is.Null);
    }

    [Test]
    public void Live_stock_is_off_by_default_and_requires_verified_basis_when_enabled()
    {
        var policy = new ErpCatalogApplicationSettings();
        Assert.That(policy.EnableLiveStockSync, Is.False);
        Assert.DoesNotThrow(() => ErpCatalogApplicationPolicy.Validate(policy));
        policy = Policy();
        policy.EnableDraftStockSync = false;
        policy.EnableLiveStockSync = true;
        policy.StockInSmallestUnitVerified = false;
        Assert.Throws<ErpIntegrationException>(() => ErpCatalogApplicationPolicy.Validate(policy));
    }

}
