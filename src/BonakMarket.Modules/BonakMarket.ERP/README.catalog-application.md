# Scheduled catalog application

The native ERP scheduler now accepts two additional opt-in operations, PublicPriceSync and DraftStockSync, using existing operation configuration/checkpoint/run history. Existing connections and Products staging behavior are unchanged. Each operation processes one bounded page under the same company lock. Admin preview only reads a sample count, never applies changes. No schema, new schedule table, public API or Core change.

Configure the existing connection ProviderSettingsJson with confirmed values only. The following illustrates the shape, not actual unit IDs or ERP unit names:

```json
{
  "PriceCurrencyCode": "IRR",
  "CatalogApplication": {
    "EnablePublicPriceSync": false,
    "EnableDraftStockSync": false,
    "PublicPricePerSmallestUnitVerified": false,
    "StockInSmallestUnitVerified": false,
    "PublicPriceIncludesTax": null,
    "NativeSmallestUnitId": null,
    "ErpSmallestUnitName": null,
    "NativePackUnitId": null,
    "ErpPackUnitName": null,
    "StockWarehouseId": null,
    "MaxSnapshotAgeMinutes": 1440
  }
}
```

Keep other existing provider settings. First verify source currency, ERP price/stock units, pack factor, warehouse semantics, tax inclusion and native quantity unit IDs. Explicitly map the ERP smallest unit name to one native QuantityUnit ID. Optionally map one ERP pack unit to a distinct native ID. Names match exactly; no inference from quantity step, SKU, minimum order quantity or display metadata. Additional unit mappings require a future design. Use 0 for warehouse only if the ERP is configured to return a verified aggregate row, otherwise select a specific warehouse ID. Missing/ambiguous data never sets price or stock to zero. Set the applicable flags true only after verification, then enable and schedule PublicPriceSync or DraftStockSync under Admin / Settings / ERP Integration / Operations for the same company/source as existing product mappings.

## Public price sync

Reads the public product feed, not customer-specific contract price history. Only already linked products in the same company/source, eligible simple products without variant attributes/combinations, grouped parent, system flag, downloads or recurring behavior; skips tax-exempt, customer-entered-price and call-for-price products. Requires exactly one native store, IRR primary currency, matching native tax inclusion and verified source denomination. Uses the existing normalized RialPrices.SalePrice, multiplied by verified units per native sale unit (one or documented integral pack size). Rejects zero/negative, overflow and excessive precision. Updates only native regular Product.Price and UpdatedOnUtc using tracked SaveChanges and native hooks. Does not overwrite special/tier prices, price calculations, compare price, tax class, publication or SKU. Review price authority and checkout quote changes before enabling.

## Draft stock sync

Reads only mapped external products, in bounded chunks of 20 exact IDs using a fixed warehouse filter; rejects duplicate, out-of-scope or potentially truncated responses. Requires a recent existing staged snapshot, active source sale/stock flags and exact unit mapping. Never sums multiple warehouses or batch rows. Floors smallest-unit quantity to whole native sale units; validates pack size against the current stock row. Only updates never-ordered, unpublished, buy-disabled simple products with ManageStock and LowStockActivity.Nothing. The existing native ProductHook runs AdjustInventoryAsync with zero adjustment after stock updates; that is why LowStockActivity must be Nothing, preventing accidental publication or buy-button changes. Native checkout subtracts local order stock; live absolute replacement would reintroduce unsent order quantities and is deliberately NOT implemented. Missing inventory is not zero. No automatic publication.

## Native reuse and verification

| Requirement | Existing source | Decision | Verification |
|---|---|---|---|
| Schedule/routing | Tasks/ErpSynchronizationTask.cs, Services/ErpOperationRunner.cs/ErpOperationRouter.cs | Extend existing operation selector/checkpoint and company lock | opt-in, disabled route, batch reset, retry |
| Mapping | Domain/ErpCatalogProduct.cs, ErpCatalogService, ErpDraftProductService | Existing immutable source identity and local product mapping; no SKU match or new table | source mismatch, deleted/duplicate mappings |
| Price | ICurrencyService.PrimaryCurrency, TaxSettings.PricesIncludeTax, native Product.Price, PriceCalculationService, StorefrontCurrencyDisplay | Apply only base IRR price after verification; native calculation remains authoritative | tax/unit/currency mismatch, pack precision, no override of special/tier |
| Stock | ProductHook, IProductService.AdjustInventoryAsync, ProductController.UpdateProductInventory, native OrderItem | Use tracked Product.StockQuantity and native hooks for never-ordered drafts; no live reset | draft stays unpublished, missing rows, batch/aggregate, fractional stock, outstanding native orders |
| Quantity unit | QuantityUnit, Product.QuantityUnitId, StorefrontApi WholesaleCardMetadata | Explicit verified IDs and exact source names; never guess cartons | pack mismatch and integral quantity tests |

Reviewed AGENTS.md, catalog.md, pricing.md, data-access.md, native-reuse-audit.md and the actual native source above. Build, SQL Server job tests, native hook integration, real read-only filtered ERP fixtures and an operator configuration walkthrough are required before enabling. Existing price history remains read-only. No tests or ERP requests were executed from the editing environment.
