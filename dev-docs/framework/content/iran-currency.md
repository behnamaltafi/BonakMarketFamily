# Iranian currency — phase 1

## Native reuse audit

| Requirement | Native symbol / source | Decision and gap | Verification |
|---|---|---|---|
| Base and exchange currency | Core/Common/Configuration/CurrencySettings.cs; CurrencyService.PrimaryCurrency and PrimaryExchangeCurrency; Admin/CurrencyController.SetPrimaryCurrency | Reuse global settings and admin controls | Persian installation test |
| Customer currency | Core/Platform/Common/DefaultWorkContextSource.ResolveWorkingCurrencyAsync; Store.DefaultCurrencyId | Reuse native published currency and store preference; only IRT is published on new Persian installs | Persian installation test |
| Fixed rate and formatting | Core/Common/Domain/Money.ExchangeTo; Currency.Rate, CustomFormatting, RoundNumDecimals | Reuse native conversion; one fractional toman digit preserves a whole rial | Round-trip assertions |
| Fresh installation | InstallationSeedDescriptors.Currencies and Stores; InstallationDataSeeder.PopulateSettings | Extend fa-IR overlays only; foreign currency rates are not valid against IRR and must not be inherited | Persian installation test and existing all-culture tests |
| Existing installation | Core/Migrations/20261204143000_IranCurrency.cs; IDataSeeder | Guarded, idempotent provisioning of an unpublished IRT only for an explicitly IRR-based installation; no change to monetary data or preferences | Migration tests and manual database verification |

## Existing database rollout

The migration intentionally does not switch an existing base or exchange currency, publish IRT, overwrite a preexisting IRT, or change historical order amounts. If the current base is USD or any other currency, confirm the actual unit of every stored monetary amount and historical order before any switch. Never relabel genuine USD amounts as IRR. Do not rerun the installer on an existing database.

After the remaining storefront, order history, payment and ERP phases are validated, use Configuration > Regional Settings > Currencies to establish IRR (rate 1), IRT (rate 0.1 relative to IRR), disable automatic exchange rates, and set the intended store currency. Review foreign currency rates, customer preferences, store mappings and old order currency snapshots before publishing IRT. Keep IRR as the accounting base. IRT is an internal code, not an ISO 4217 code. Existing IRT records must be checked manually. The display precision is one decimal so a whole rial is not lost.

For new Persian installations the native installer configures IRR as base and IRT as the sole published currency. Sample catalog amounts are illustrative and are not exchange-rate converted.

## Scope and verification

This change is limited to seed configuration and conservative existing-database provisioning. Storefront cart/order responses, OData, payment and ERP amount contracts are not changed in phase 1. Do not deploy the full customer-facing currency switch until those phases are complete. Run the existing installation suite, targeted Iran currency tests, full build and SQL Server integration smoke tests before release. No production database operation is part of this change.

## Phase 2 — catalog

| Requirement | Native source | Decision | Verification |
|---|---|---|---|
| Product cards, detail, quote, discounts, tiers and retail | Core/Catalog/Pricing/Services/PriceCalculationService.CreateDefaultOptions; StorefrontApi/Services/ProductCatalogMapper and CatalogFacade.QuoteAsync | Reuse existing working-currency calculation and price ACL; no additional conversion of calculated Money | Existing catalog/quote tests; IRR/IRT end-to-end smoke pending |
| Filter bounds, range and ranking | Core/Common/Extensions/ICurrencyServiceExtensions.ConvertToPrimaryCurrency and ConvertFromPrimaryCurrency; StorefrontApi/Queries/ProductCatalogQueries | Thin adapter: working-currency bounds are converted once before SQL; convert only aggregated facet endpoints; preserve base ordering and ACL | StorefrontSearchContractTests and HomeCatalogSqlServerTests |
| Contract and discovery | StorefrontExperienceController.Bootstrap; CatalogController.Facets; ProductFilterRequest and ProductFacetsRequest | Use working currency for all customer price filters; no conversion flag | SwaggerContractTests |
| OData | WebApi/Controllers/Catalog/ProductsController.CalculatePrice and native entity routes | Preserve integration/base semantics on raw entity routes, calculated endpoint already accepts targetCurrencyId; no breaking OData contract changes | Integration smoke pending |

Storefront list, detail, native quote and retail metadata already return working-currency values and must not be converted a second time. All list, facets and frequently-purchased price bounds use the working currency. The facets range is still catalog/special price before taxes and customer/tier discounts, not a quote. Sorting remains equivalent for a positive exchange rate. OData raw price fields remain base currency for integration clients; customer-facing calculated prices should use the Storefront API. Cart, checkout, order history, ERP and payment remain outside this phase.

Tests are added but must be executed in a .NET 10 environment before merge.

## Phase 3 — cart and checkout

| Requirement | Native source | Decision | Verification |
|---|---|---|---|
| Cart lines, discounts, tax, shipping, credit, gift cards and rewards | OrderCalculationService.GetShoppingCartSubtotalAsync/GetShoppingCartTotalAsync; CartStateReader; ICurrencyService.ConvertToWorkingCurrency | Thin transport projection; return working amounts in existing fields; native primary amounts remain internal. Do not recalculate totals, round amounts a second time, or expose hidden prices | StorefrontCurrencyDisplayTests; native cart integration pending |
| Shipping quotes and selected method | ShippingService.GetShippingOptionsAsync; CheckoutOptions.QuoteShipping; CheckoutSessionsController.SetShipping | Return working rate/code; validate against freshly converted native quote; persist primary rate | Projection tests; shipping integration pending |
| Final review and confirmation | CheckoutSessionsController.GetReview/Confirm; native ProcessPaymentRequest.ExpectedOrderTotal | Return working total/code; validate accepted observation and pass server-derived primary amount to native guard | Projection tests; offline confirmation integration pending |
| Transfer between wishlist and cart | ShoppingCartService.CopyAsync and MigrateCartAsync | Use primary currency for stored CustomerEnteredPrice as native migration does | Transfer integration pending |

The project is pre-launch. A single customer currency contract replaces the dual display DTOs. Native calculation owns rounding; no extra rounding or duplicate tax/discount rules. Unknown or withheld amounts remain null. No database or Core changes in this phase.

## Phase 4 — historical orders and invoices

| Requirement | Native source | Decision | Verification |
|---|---|---|---|
| List, details, line amounts and refunds | OrderProcessingService.PlaceOrder stores CustomerCurrencyCode/CurrencyRate; Money.Exchange (also used by ConvertToExchangeRate); StorefrontApi/Queries/OrderQueries | Convert ordinary numeric fields after SQL paging. Use a code-only Currency because no formatting is needed; no DB lookup or current rates. Preserve raw database amounts; null output if historical metadata invalid | OrderCurrencyDisplayTests; owned-order integration pending |
| Payment status | StorefrontApi/Controllers/OrdersController.PaymentStatus | Convert total/refunded in ordinary fields, no payment or refund mutations | Projection tests; integration pending |
| Native print and PDF | Web/Controllers/OrderHelper.PrepareOrderDetailsModelAsync and GeneratePdfAsync; OrderService.GetOrderTotalInCustomerCurrencyAsync | Reuse existing historical conversion; fallback to stored currency code when definition removed, never silently relabel as working currency | Browser/PDF smoke pending |
| Order email | Core/Platform/Messaging/Services/MessageModelProvider.OrderParts and MessageModelHelper.FormatPrice | Remove redundant tax-rate conversion; FormatPrice already applies historical rate | Email smoke with itemized tax rates pending |
| Returns and admin | ReturnsController quantity-only contract; Admin/OrderController primary-currency totals/refunds | Preserve native mutation and amount contracts; actual refunded amount exposed via historical order amounts | Regression smoke pending |

No migration changes or changes to historical persisted amounts. The native Order does not persist its historical
base-currency code, so raw amounts must not be relabeled as current IRR. Historical display is a direct snapshot-rate
conversion without reapplying current cash-rounding settings. Native PDF can still format/round according to its
existing rules. The two small native fixes address invoice labeling and email double conversion only.

## Phase 5 — ERP and payment boundaries

| Requirement | Native source | Decision | Verification |
|---|---|---|---|
| Incoming product/contract/stock prices | ERP/Providers/Varanegar/VaranegarProvider and VaranegarSettings; Core/Common/Domain/Money.ExchangeTo | Add explicit per-connection PriceCurrencyCode (IRR/IRT/null), raw and normalized IRR previews; no live application or migration | VaranegarProviderTests |
| Outgoing ERP order/invoice | ERP README, ErpCatalogService and provider contracts | Not implemented in current ERP module; do not invent writes or assume unit. Require verified outgoing contract, historical base amount provenance, exact denomination, ReferenceKey and reconciliation | Blocked pending provider write implementation and contract |
| Offline payment and refunds | OfflinePaymentProviderBase.ProcessPaymentAsync; OrderProcessingService.PlaceOrder; RefundPaymentRequest.AmountToRefund | Preserve native primary amounts; offline provider has no gateway transport. No conversion of checkout expected amounts | Existing order/payment tests pending |
| Online gateway | Core PaymentMethodBase and native payment request/response contract; storefront native online payment disabled | No online gateway implementation in this branch. Before enabling one, follow provider-specific request/verify/refund currency rules; retain expected amount/unit and provider reference durably. Reject unrepresentable amounts, duplicate callbacks and mismatches; no client-supplied paid state | Blocked pending actual provider and test credentials |

For Varanegar the supplied document does not establish a price unit. Until the merchant verifies it,
keep PriceCurrencyCode null. All price normalization is fixed denomination conversion to IRR via native
Money.ExchangeTo, independent of store working currency. Raw snapshots stay unchanged; no amount is
converted twice. No payment mutation, checkout change, new gateway, or ERP write is introduced.

## Pre-launch contract simplification

StorefrontApi uses one customer currency per monetary response: current working currency for catalog,
filters, cart, wishlist, shipping and checkout; stored customer currency for historical orders.
Native accounting and payment remain primary. No nested display DTO or useDisplayCurrency switch.
Shipping selection requires currencyCode alongside observedRate. Confirmation accepts the working
quote, validates exact amount/code/fingerprint/revision and passes only the server-derived native
total into ProcessPaymentRequest.ExpectedOrderTotal. Durable attempts retain the accepted observation.
The native order guard and existing idempotency/reconciliation policy are unchanged.
Order amounts are nullable for invalid historical metadata. Reward entries linked to an owned order
use its stored rate; unlinked primary amounts use current working currency. OData raw integration
contracts and ERP source previews are unchanged. Update generated clients/Swagger and clear old
development checkout drafts before testing; never clear unresolved payment attempts automatically.
Run targeted contract, serialization, SQL translation and actual provider integration tests before merge.

## Refactor source review — current payment and ERP boundaries

The earlier phase-5 section describes its original implementation stage. The current branch contains online payment and ERP sales/receipt adapters. Their existence is not evidence of live provider verification or production readiness. Online checkout and durable PaymentAttempt creation share the exact positive whole-rial Int64 rule (Core/Common/Domain/RialPaymentAmount.cs); the three supported wire adapters require the persisted rial amount. A reported provider result is not sufficient by itself to settle a native order. ERP receipt conversion is separate: an explicitly configured IRR/IRT unit, exact divisibility by ten for IRT, and a maximum of 999999999999 in the target unit. An unrepresentable receipt is rejected, not rounded. Catalog price normalization and customer display may legitimately use fractional decimal amounts. Do not substitute current rates for historical order rates. No monetary persistence, currency configuration, provider activation or migration change is part of this refactor. The added source tests have not been executed.
