# Custom module integration fixes

Follow-up to PR #53, based on 1be368cffeff0c1703f9170245d942d2fb94cc09. Scope explicitly approved: seven integration findings. Keep refactor branch unchanged; no schema migration, API input/output shape changes, CI modifications, database writes or provider calls. No build/test execution per user direction.

## Phase 1 — OData permission and messaging monitor

Native reuse audit (read AGENTS.md, security.md, native-reuse-audit.md and Messaging README):
| Requirement | Native source | Decision and gap | Verification |
| --- | --- | --- | --- |
| Language PATCH authorization | WebApi/Controllers/Localization/LanguagesController.cs; native Permission attribute; PUT already uses Configuration.Language.Update | Correct copied Category.Update permission; no route/body changes | Review native ACL with language-only and category-only roles in staging. |
| Count truly claimable messages | Messaging/Tasks/MessagingWorker.cs, ProcessingOptions.From, MessageClaimStore and QueueQueries; MessagingAdminController loads global settings | Reuse exact claim eligibility including enabled queue, retry and partition ordering; keep waiting counts independent of pause | DashboardDueCountRespectsPartitionOrderingRetryAndPause in existing opt-in SQL fixture; not run. |

Native German mutation policy is a separate finding; not changed by the permission fix. Dashboard DueMessages is a snapshot, not a promise of immediate claims while the worker is down. No change to scheduling or message delivery.

## Phase 2 — independent SMS history persistence

Native reuse: read MultiSms README, SmsGatewaySender, ISmsHistoryWriter implementation, module Startup and native dbcontextfactory.md. Use the already registered pooled IDbContextFactory<SmartDbContext> only for history writes and cleanup; retain scoped read-only admin queries. Suppress ambient TransactionScope while writing; each attempt reloads the committed history row in a fresh context and saves parent metadata plus attempt together. No new table, no change to transport/failover, OTP privacy policy or public API. The caller retains detached metadata and never flushes unrelated tracked entities. History remains best-effort, including if independent SQL operations are blocked or fail. Existing cleanup cadence retained. SQL regression SmsHistoryNeverFlushesCallerBusinessChanges checks unrelated caller changes remain uncommitted while message and attempt persist in an isolated test database. Not executed. Verify real native hooks/pooling and SQL transaction behavior before deployment.

## Phase 3 — technical SKU search

Native reuse: read search.md, Storefront README.search, ProductCatalogQueries.SearchSourceAsync, CatalogText, StringExtensions.Persian and Core TermSearchProduct.CreateExpression. Native excludes SKU from Persian normalization, while Storefront simple Persian path folded it. Preserve native search mode and raw term for SKU only; localized names and short descriptions continue normalizing, all three endpoints share SearchSourceAsync, advanced/non-Persian search stays native. Null-safe raw field comparison; no stored SKU, data, API shape or ACL change. Six source-only cases for exact/prefix/contains and null, including Arabic/Persian variants. SQL equality remains dependent on database collation and existing parsing differences. Not run.

## Phase 5 — Varanegar catalog application capability

Native reuse: read ERP README.catalog-application, README.order-dispatch, VaranegarProvider and VaranegarSettings, IErpCatalogApplicationProvider, ErpProviderResolver, ErpCatalogApplicationService.RunPageAsync, ErpCatalogApplicationPolicy, ErpOperationRunner and ErpNativeOrderGuard. Declare existing implemented capability; it inherits IErpProductProvider and IErpInventoryProvider. Preserve all prior capability identities, method bodies, default read-only switches, validated units, connection enabled, enabled/scheduled operation and native policy. No configuration edits or ERP calls. Existing previously opted-in and scheduled routes may now run: explicitly review/disable those routes before deployment, then opt in after verifying currency, tax, inventory ownership, quantities and source mapping. Paid-order dispatch remains guarded by its own approval and order-write policies. Added resolver/default-disabled regression using fake HTTP; not run. Also corrected a static source defect in ErpNativeOrderGuard.RebuildEvidenceAsync after earlier extraction: call its own BuildAsync instead of undefined nativeOrders receiver (confirmed caller is ErpNativeOrderQueue); no behavior or contract change intended. This fix is on the follow-up branch only.
