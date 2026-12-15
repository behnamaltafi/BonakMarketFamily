using BonakMarket.ERP.Contracts;

namespace BonakMarket.ERP.Services;

public static class ErpOperations
{
    public static readonly string[] ReadOperations = ["Products", "Prices", "Inventory", "Categories", "Warehouses", "Customers", "Orders", "Invoices", "InvoiceDetails", "ReturnedInvoices", "Receipts", "Settlements", "Distributions", "PublicPriceSync", "DraftStockSync", "LiveStockSync", "ContractPriceSync"];
    public static readonly string[] ScheduledOperations = ["Products", "PublicPriceSync", "DraftStockSync", "LiveStockSync", "ContractPriceSync"];
    public static Type Capability(string operation) => operation switch
    {
        "Products" => typeof(IErpProductProvider),
        "Prices" => typeof(IErpPriceProvider),
        "Inventory" => typeof(IErpInventoryProvider),
        "Categories" => typeof(IErpCategoryProvider),
        "Warehouses" => typeof(IErpWarehouseProvider),
        "Customers" => typeof(IErpCustomerProvider),
        "Orders" => typeof(IErpSalesProvider),
        "Invoices" => typeof(IErpSalesProvider),
        "InvoiceDetails" => typeof(IErpSalesProvider),
        "ReturnedInvoices" => typeof(IErpSalesProvider),
        "Receipts" => typeof(IErpSalesProvider),
        "Settlements" => typeof(IErpSalesProvider),
        "Distributions" => typeof(IErpSalesProvider),
        "PublicPriceSync" => typeof(IErpCatalogApplicationProvider),
        "DraftStockSync" => typeof(IErpCatalogApplicationProvider),
        "LiveStockSync" => typeof(IErpCatalogApplicationProvider),
        "ContractPriceSync" => typeof(IErpContractPriceProvider),
        _ => throw new ErpIntegrationException("unsupported_operation")
    };
}
