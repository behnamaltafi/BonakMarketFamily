# ERP Integration

Install BonakMarket.ERP in the module manager. SQL Server only. Configure from Admin / Settings / ERP Integration.
The implementation deliberately uses one module, existing DI, FluentMigrator, SmartDbContext and admin permissions.
No changes to Core, OData, checkout, or identity.

## Varanegar first provider

Source: supplied Varanegar_ThirdParty_Webservice_01 PDF (64 pages; document has inconsistent revision metadata).
Supported read operations:
- Products: ThirdPartyProductInfoOData (PDF pages 8–9)
- Contract prices: ThirdPartyPriceHistoryOData (10–11)
- Inventory: ThirdPartyStockProductInfoOData (12)
- Warehouses: ThirdPartyStockDCListOData (36)
- Category hierarchy: ThirdPartyProductGroupInfoOData (45)
- Login: /api/auth/login (42), Token and expiresAt. Choose VaranegarLogin or None. Enter username and password separately; both are encrypted together. The confirmed request uses username/password strings, rememberMe (boolean), accYear (integer), and centerId (integer). The response contains token and expiresAt (offset-aware timestamp). Set AccYear and CenterId per connection in authentication options; both must be positive integers for enabled non-legacy connections. RememberMe defaults to false. Existing FiscalYear and DistributionCenterId string values are accepted as aliases and sent as JSON numbers; explicit legacy wire-name overrides remain supported, but new connections should use the confirmed names. Existing connections without the year or center must be configured before the next login. Encrypted legacy raw login bodies are unchanged until credentials are replaced. Tokens are cached per connection/configuration version, with one GET replay on 401.
- Read requests use GET, bounded $skip/$top and $orderby=Id, accepting standard value envelopes or arrays and same-base next links. Confirm the deployed OData version and pagination against real fixtures.

### Authentication options (admin JSON)

Example only; use the actual fiscal year and center assigned to each connection.

```json
{
  "LoginPath": "api/auth/login",
  "AuthorizationScheme": "Bearer",
  "RememberMe": false,
  "AccYear": 1405,
  "CenterId": 1
}
```

These settings reuse the existing AuthenticationSettingsJson column and admin editor.
No database migration or credential reset is needed for connections with valid existing values.
Do not place usernames, passwords or tokens in this JSON.

## Safety and scope
Connections default disabled. Company code + connection code identify a connection; a product external ID is unique within a company and immutable SourceCode. Use the same SourceCode only when two connections address the same external identity namespace; a different database/year that resets IDs needs a different source. One local product may belong to only one staged ERP product (filtered SQL unique index). Explicitly link an existing BonakMarket product by ID or create an unpublished, purchase-disabled draft with a selected product template. SKU conflicts (including variants and deleted products) require manual mapping; there is no auto-match by SKU, no auto-publish and no deletion based on an incomplete feed. Product staging is a repeatable atomic bounded page import with execution history. Configure a Products route in Operations first. The native ERP task stages one bounded page per due company per tick; checkpoint resets after a short/empty page. Other routes support read-only previews, except the explicitly enabled catalog application routes described below. Offset paging is not a consistent snapshot if ERP rows change mid-run; no missing rows are deleted. Product routes, route changes and connection edits use a company-scoped SQL Server application lock. Connection changes to a different source do not automatically reassign existing local products. The source code migration backfills existing records using the original connection code. Existing installations can register the native task from Operations. Restart/retry replays a page safely; there is no automatic publication. Each product's canonical snapshot is saved, including pack and public price. Contract prices and stock are read-only previews; stock warehouse ID 0 maps to IsAggregate=true and a null WarehouseId; it must not be added to warehouse rows. Negative price sentinel becomes null; date strings are preserved. No contract price overwrites public product price. The PDF does not define money unit or final pricing precedence. Configure explicit deployment allowlist BonakMarket:ERP:AllowedAuthorities:0 (example erp.example.com:8443) and network egress rules for the ERP host; only trusted admins may set connection URLs. HTTPS, no redirects, same-origin next links, bounded response, bounded timeout; persist shared Data Protection keys. Never log request/response credentials. Disable login only when the ERP administrator has explicitly allowed unauthenticated access.

## Customer provider
See [standalone customer operations](README.customers.md) for lookup and explicitly enabled create/update, and [customer mapping](README.customer-mapping.md) and [customer monitoring](README.customer-monitoring.md) and [profile preview](README.customer-profile.md) and [purchase customer preparation](README.customer-purchase.md). See the [ERP test guide](README.customer-tests.md) for executable scenarios and merge gates for persistent customer relationships and reconciliation. No automatic login/customer registration integration is included; applied online payment enrollment is described below.

## Sales, treasury and distribution reads
See [sales operations](README.sales.md) for standalone paged reads and safe previews. See [explicit sales writes](README.sales-writes.md) for opt-in standalone order, receipt and distribution commands. No direct checkout changes. The existing durable payment fact is used for opt-in order enrollment.

## Order evidence and reconciliation
See [order evidence](README.sales-reconciliation.md) for native order association, durable returned document identities and bounded read-back. Unknown outcomes remain blocked.

## Applied payment enrollment
See [payment automation](README.payment-automation.md) for the opt-in existing PaymentGateway Outbox/Inbox subscription. No changes to checkout or payment API.

## Automatic receipt and settlement
See [receipt automation](README.receipt-automation.md) for the opt-in full-payment single-invoice workflow, durable receipt submission and read-back.

## Scheduled order dispatch
See [native order dispatch](README.order-dispatch.md) for explicit order staging and the bounded scheduled worker. Applied-payment enrollment and automatic receipt are independently opt-in as described above.

## Scheduled catalog application
See [catalog application](README.catalog-application.md) for opt-in public base-price application, draft stock synchronization and reduction-only live stock. Admin inventory switches can disable both ERP stock writers when external SQL jobs own stock. Automatic replenishment remains unsupported.

## Customer-specific contract pricing
See [contract pricing](README.contract-pricing.md) for the opt-in exact-customer native price calculator and bounded scheduled snapshots.

## Not yet enabled
Automatic live stock replenishment/replacement, contextual customer-group/region/payment price precedence, cursor/delta sync and full snapshot consistency, automatic customer registration, split-order or partial-payment treasury automation, authoritative unknown-outcome recovery and contextual contract price precedence require subsequent phases. Varanegar CreateOrder supports ActionType 1 (request only) and 5 (request + special invoice), plus free-invoice actions in revision history. Standalone write commands validate ReferenceKey, Persian date, smallest-unit quantities and MessageType semantics; automatic request-only order and single-invoice receipt workflows now persist exact document evidence; live contract verification and uncertain-outcome recovery remain required. Do not use a live write as a test.
No new dependencies. Build and validate the migration on a disposable SQL Server database before deployment. Real endpoint fixtures, authentication parameters and currency/unit/warehouse policies are required before production rollout.

## Tests
Provider contract tests are in BonakMarket.Core.Tests/ERP. Run `dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj --filter "FullyQualifiedName~VaranegarProviderTests|FullyQualifiedName~VaranegarSalesProviderTests|FullyQualifiedName~VaranegarSalesWriteProviderTests|FullyQualifiedName~ErpCatalogApplicationPolicyTests"` before use. Tests use a fake HTTP handler, not live credentials.

Provider-specific non-secret settings and authentication options use validated JSON; credentials use separate write-only fields. Add an IErpAuthenticator for a new mechanism without editing the catalog transport. Auth UI for future credential types is not implemented. No new CI workflow; use the existing Jenkins pipeline.

## Deployment configuration
Set `BonakMarket__ERP__AllowedAuthorities__0=erp.example.com` (include a non-default port if necessary) in the application environment. The allowlist fails closed, so no ERP requests work before setup. Deploy with persistent shared Data Protection keys and restrict network egress. The observed login request and response were confirmed in Postman on 2026-12-02. Additional request headers and deployed OData endpoints still require live verification. The observed endpoint uses HTTP; the existing HTTPS-only destination policy is unchanged. Use an HTTPS endpoint or a secured HTTPS proxy; an allowlist entry alone does not permit HTTP. Configure the Products route for manual or scheduled staging. Register the native task for already-installed modules and enable its schedule. All write and automatic enrollment settings are disabled by default; see the respective guides.

Connection edits invalidate the token cache key and reset the route checkpoint; old cached tokens expire locally within at most one hour. Concurrent or stale edit forms are rejected. Changes to the external identity namespace require a new connection with a different SourceCode.

## Price currency (Iran)

In Admin / Settings / ERP Integration / connection edit / Provider Settings JSON, set
`"PriceCurrencyCode": "IRR"` or `"PriceCurrencyCode": "IRT"` only after confirming that the
product, contract-price and inventory SalePrice fields all use that unit on the deployed ERP.
The default is null (unknown). Invalid codes fail validation and are rejected before catalog HTTP calls.
Existing raw price fields keep their meaning; new SourcePriceCurrencyCode and RialPrices are stored
with each fetched product snapshot or returned in price/inventory previews. RialPrices is null when
the unit is unverified. Null and negative price sentinels remain null; zero remains zero.
Tax, Charge, quantities, units, and date fields are not converted. Their semantics need separate confirmation.
The normalized prices are explicitly IRR, not a declaration of the current BonakMarket base currency.
No existing snapshots are rewritten: refresh staging to obtain new metadata. Do not apply a preview directly to live products. The opt-in price application route independently verifies IRR primary currency, source units and tax basis.
