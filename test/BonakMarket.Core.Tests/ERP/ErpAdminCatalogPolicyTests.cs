using BonakMarket.ERP.Controllers;
using BonakMarket.ERP.Providers.Varanegar;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpAdminCatalogPolicyTests
{
    [TestCase("PublicPriceSync")]
    [TestCase("DraftStockSync")]
    [TestCase("LiveStockSync")]
    [TestCase("ContractPriceSync")]
    public void Generic_connection_editor_recognizes_each_catalog_write_opt_in(string operation)
    {
        var settings = new VaranegarSettings();
        Assert.That(ErpController.HasCatalogOptIn(settings), Is.False);
        settings.CatalogApplication.EnablePublicPriceSync = operation == "PublicPriceSync";
        settings.CatalogApplication.EnableDraftStockSync = operation == "DraftStockSync";
        settings.CatalogApplication.EnableLiveStockSync = operation == "LiveStockSync";
        settings.ContractPricing.Enabled = operation == "ContractPriceSync";
        Assert.That(ErpController.HasCatalogOptIn(settings), Is.True);
    }
}
