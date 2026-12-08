# Phase 11 review and release checklist

## Source review

| Requirement | Native symbol / source | Review decision | Verification |
|---|---|---|---|
| Payment fact | PaymentGateway/Services/OnlinePaymentSettlementService.cs and PaymentAppliedOutbox.cs; Messaging local inbox transaction | Keep existing durable fact and scoped local intent; explicitly require finance approval for capture accounting, not bank credit | envelope, payment identity, capture approval, transactional rollback and duplicate reservation fixtures |
| Order and receipt | ERP ErpNativeOrderGuard, ErpSalesWriteJournal, ErpReceiptAutomation, VaranegarSalesWriteProvider | Refunded or stale mapped orders blocked before HTTP; durable Pending before POST; unknown outcome remains non-replayable; receipt requires explicit zero cash/cheque values | queue route change, unknown outcome, receipt identity/amount and missing field tests |
| Public price and stock | ERP ErpCatalogApplicationService, native ProductHook and native permissions | All application operations require enabled/scheduled route and provider opt-in; exclude gift cards from public base price; reduction-only live stock | disabled and unscheduled route fixtures, stock ceiling policy |
| Personalized pricing | Core CatalogStarter, IPriceCalculator, IDisplayControl; StorefrontController NoStore | Keep native price pipeline; mark registered customer computations uncacheable even on fallback when route enabled; no global customer price cache | scoped customer/store SQL fixture, ambiguous/expired rates; actual MVC/CDN integration still needed |
| Scheduler | ERP ErpSynchronizationTask and ErpOperationRunner | Order/receipt dispatch first, independent catalog route scopes; no additional scheduler or parallel DB access | static route/scope review; runtime task duration/fairness verification pending |
| Administration | ERP ErpController, ErpContractPricingController, native Permissions.Catalog.Product.Update and LocalizedDisplay | Require product update for generic route and connection JSON changes that can enable or alter catalog effects; dedicated page checks explicitly; localize input labels/hints and errors | opt-in policy fixture; full authorization and UI verification pending |

## Build and verification

No SDK or accessible git transport in the editing container; no GitHub Actions run found for the reviewed branch at review time. Do not treat authored tests as passed. Existing repository CI is unchanged. On the development workstation from the checkout root:

```bash
dotnet build BonakMarket.sln -c Release
dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~.ERP.&TestCategory!=ERP.SqlServer"
```

Set BONAK_ERP_TEST_SQLSERVER to a dedicated local SQL Server test connection before running the relational fixture (creates and drops isolated randomly named test databases; never use production). Then:

```bash
dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj -c Release --no-build --filter "TestCategory=ERP.SqlServer"
dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~PaymentAppliedOutbox|FullyQualifiedName~Platform.Messaging|FullyQualifiedName~OrderPlacementSafetyTests|FullyQualifiedName~PriceCalculationServiceTests"
```

Verify native module installation/dependency order, Razor compilation, locale resource loading, and login/guest/registered two-customer storefront quote/cart/checkout/payment totals and native OData public price behavior. Verify both snapshot age and a full sweep with actual rate cardinality; a slow provider still lengthens the scheduler tick. Use non-production ERP to confirm OData field types, dates, currency/tax, write schemas, order IDs and receipt/settlement readback. Explicitly approve mapped clearing account and finance policy; no bank settlement feed is implemented. Coordinate exclusive stock writer and checkout concurrency; never enable raw absolute replenishment. Contextual price priority, multiple-invoice/partial receipts, bank credit verification and authoritative unknown-outcome recovery remain out of scope. Keep all write and application switches off until relevant gates pass. No migration or external schema changes, no live ERP calls, no production changes; draft PR is not merge-ready until build and tests pass.

## Protected ERP metadata

The existing native GenericAttributes API and generic admin editor can read or mutate generic attributes with non-ERP permissions. Sensitive sales evidence and contract snapshots therefore use native ASP.NET Core Data Protection, with distinct purposes and entity-ID binding. No plaintext fallback is accepted. Missing, invalid or cross-entity metadata cannot authorize a sales POST or supply a contract price. The authoritative sales run/correlation reservation remains in ErpSyncRun; deleting its attribute does not allow resubmission. Generic editor deletion, duplicate rows and replay of still-valid ciphertext can still cause denial of service or stale observations; restrict generic attribute administration to trusted operators. Persist and share the application's Data Protection key ring across deployments/instances as for ERP login credentials, including historical keys. Loss of keys makes existing sales evidence unavailable for automatic dispatch or reconciliation; review manually, never recreate the reservation. Pre-release plaintext sales evidence is intentionally not accepted; never migrate or resend unreviewed payment commands. Contract snapshots can be refreshed by the existing job. No database schema change.
