# Elasticsearch product search — implementation checkpoint

Target: develop at 6efef3c77dd4de2c39792479c40c10c66c1e01ce.
Status: phases 0–3 checkpoints plus phase 4 inactive generation provisioning and bounded bulk/page primitives; **not release-ready**.
No search requests are routed to Elasticsearch, no actual index has been created by this implementation session, and no existing module, native project, database schema or public contract is changed.

## Architecture and ownership

Core remains the authority for catalog, search semantics, product lifecycle, stock, price, currency and visibility. StorefrontApi remains the delivery adapter. This optional module owns Elasticsearch transport, derived index, indexing workflow and provider-specific diagnostics/configuration. Core must never depend on this module or StorefrontApi. SQL remains authoritative. No new microservice, cache or general-purpose message queue.

Native provider interfaces are extension points, not proof of a working provider. CatalogSearchService.SearchAsync checks the index provider; PrepareQuery always resolves the named LINQ service. ProductCatalogQueries.SearchSourceAsync calls PrepareQuery, not SearchAsync. Registering an IIndexProvider alone therefore cannot change the three storefront endpoints. Do not register a provider globally until native MVC/admin caller security, complete filter translation and fallback have been reviewed.

## Native Reuse Audit

Paths below are relative to src unless explicitly indicated. Read dev-docs/framework/platform/search.md, dev-docs/framework/web-api/native-reuse-audit.md and dev-docs/compose/modules before extending the framework.

| Requirement | Native source and symbol | Decision / gap | Verification gate |
|---|---|---|---|
| Optional module | BonakMarket.Modules/Directory.Build.props; BonakMarket.Build/BonakMarket.Module.props; Messaging/Module.cs and Startup.cs under BonakMarket.Modules/BonakMarket.Messaging | Reuse module manifest, ModuleBase, StarterBase and native settings. Add provider module only. | Standalone module build, private dependency output and installed/uninstalled behavior. |
| Engine integration | BonakMarket.Core/Platform/Search/Indexing/IIndexProvider.cs, IIndexingService.cs, Backlog/IIndexBacklogService.cs; Platform/Search/ISearchEngine.cs; Bootstrapping/SearchStarter.cs | Reuse supported abstractions where safe; defaults are null indexing/backlog. Do not replace these until consumer compatibility is demonstrated. | Native MVC search, absent provider and provider error tests. |
| SQL search | BonakMarket.Core/Catalog/Search/CatalogSearchService.cs, LinqCatalogSearchService.cs; BonakMarket.Modules/BonakMarket.StorefrontApi/Queries/ProductCatalogQueries.cs | Reuse PrepareQuery for existing SQL scope, fallback and query composition. Add only a bounded candidate adapter for opted-in smart terms. | Exact/StartsWith/Contains and disabled provider regression; SQL translation and actual provider tests. |
| Term normalization and policy | BonakMarket.Modules/BonakMarket.StorefrontApi/Services/CatalogText.cs; Core/Catalog/Search/Configuration/SearchSettings.cs | Reuse native normalization and field selection; dedicated analyzer only for new index, exact identifiers are not folded. Explicit opt-in before expanding searchable fields or match mode. | Persian/Arabic, ZWNJ, digits, mixed language, SKU/GTIN cases. |
| Visibility | BonakMarket.Modules/BonakMarket.StorefrontApi/Security/StorefrontScope.cs | Reuse SQL scope for active roles, store, publication, availability windows and category ancestry. No authoritative ACL decisions from the index. | Hidden/deleted/cross-store/revoked ACL and localized brand/category text cases. |
| Filters, facets, ordering | StorefrontApi/Queries/ProductCatalogQueries.cs; StorefrontApi/Services/CatalogFacade.cs | Reuse category, brand, specification, stock, tier, discount, price/currency filters, native price mapping and existing ranking. Apply to complete candidate set before count/page; never drop hits after pagination. | Compare list/facet counts, explicit sort, page boundaries, role-specific tiers and prices. |
| Autocomplete | StorefrontApi/Services/CatalogFacade.cs: InstantSearchAsync/InstantSearchPolicy | Keep existing limits and scoped brand/category groups. Reuse shared product candidate selection; no private fields. | Same eligible product set, min length, hasMore, no price in suggestions. |
| Lifecycle | BonakMarket.Core/Catalog/Products/Hooks/ProductHook.cs and ProductVariantAttributeCombinationHook.cs; Core/Catalog/Bootstrapping/CatalogStarter.cs | Reuse module hooks/events where atomic capture is proven. ProductHook uses nested saves and ExecuteUpdateAsync; after-save is not proof of commit. Audit every mutation path, including relationships, localized records and deletes. | Rollback, new identity, nested saves, bulk import and deletions. |
| Messaging | BonakMarket.Modules/BonakMarket.Messaging/Contracts/IOutboxPublisher.cs; Services/OutboxPublisher.cs, InboxProcessor.cs; README.md | Reuse transaction-scoped outbox; local inbox handlers prohibit external HTTP. They may stage durable search index work only. External index writes run after commit in a bounded worker, not inside InboxProcessor. Reuse native index backlog interface if it can meet durable claim/version requirements; no duplicate generic queue. | Rollback, lease loss, crash after external success before acknowledgement, retries and reordered mutations. |
| ERP | BonakMarket.Modules/BonakMarket.ERP/README.catalog-application.md | ERP tracked native saves and externally managed inventory both exist. Keep commercial decisions in native SQL and include direct SQL/import reconciliation for indexable fields. | External SQL edits without hooks, deletion and related entity changes. |
| Admin and localization | Messaging/Module.cs, Configuration/MessagingSettings.cs and Localization under BonakMarket.Modules/BonakMarket.Messaging; Core/Platform/Configuration/Services/ISettingFactory.cs; Web/Areas/Admin/Controllers/SearchController.cs | Reuse native global settings and admin patterns; new provider controls only. Endpoint and API key are infrastructure secrets, not editable arbitrary request URLs. | Permission, antiforgery, protected secrets, localization and setting invalidation. |
| Performance and monitoring | StorefrontApi/Services/CatalogFacade.cs; Messaging/Monitoring/MessagingHealthCheck.cs | Measure end-to-end including SQL and mapping. Optional search failure is not host liveness failure. | Baseline, P95, query plans, fallback under load, bounded time and memory. |

Remaining discovery: trace actual hook transaction boundaries, bulk importer, ACL/store/category/translation mutations, native provider consumers and SQL candidate materialization; validate server/client and module packaging in the real environment. The audit is a checkpoint, not a claim that those paths are verified.

## Phase 1 foundation

The module uses the official client, provisionally pinned to 8.19.29 for the 8.19 server line (NuGet confirms net10.0 compatibility). Confirm the deployed server minor and support policy before enabling; no server is deployed by this change.

The client is lazy, shared per host, HTTPS only, API-key authenticated, with optional CA SHA-256 pinning (otherwise normal platform TLS validation), a 750 ms request timeout, 500 ms ping timeout and no client retries. The connectivity probe has a one-second linked budget and returns internal states only. Reachability is not index readiness. No host health endpoint, background poll or active search registration is introduced.

Trusted host configuration (environment/secret store, never committed values):
- BonakMarket__Search__Elasticsearch__Endpoint: HTTPS base endpoint on the private network.
- BonakMarket__Search__Elasticsearch__ApiKey: dedicated encoded API key.
- BonakMarket__Search__Elasticsearch__CaFingerprint: optional trusted CA fingerprint.

The initial connection configuration is immutable for the host lifetime; restart after rotating credentials or endpoint. Admin business settings remain native ISettings. Never expose the API key, raw debug responses or connection details to storefront clients. Separate least-privilege read and indexing credentials and an admin-managed protected connection workflow must be completed before rollout. The native module packaging mechanism requires the private Elastic dependency chain; verify output after restore/build. Solution/CI integration is not modified in this checkpoint.

## Ordered implementation plan

| Phase | Acceptance gate |
|---|---|
| 0 | Finish mutation path audit, candidate transport prototype design and benchmark baseline. |
| 1 | Secure connectivity and feature flag, optional diagnostic, no startup dependency; validate packaging and server compatibility. |
| 2 | Explicit strict mapping; product/language/store-aware projection and identifiers; no customer-specific prices or personal data. |
| 3 | Persian analyzer and exact identifiers; validate tokenization, compound forms and numbers against real catalog. |
| 4 | Bounded keyset bulk build with persisted progress, item failures, cancellation and lock; no active alias yet. |
| 5 | Atomic outbox capture, durable work/version fencing, idempotent after-commit bulk indexing, reconciliation of direct SQL and related changes. |
| 6 | Exact, phrase, prefix, bounded fuzzy, autocomplete; preserve existing configured fields/modes unless explicitly opted in. |
| 7 | Relevance weights and stable product ID ties; explicit SQL ordering always wins; evaluate representative relevance corpus. |
| 8 | Scoped, audited synonyms; validate sets before activation; no identifier expansion. |
| 9 | Wire existing storefront products/suggestions/facets through one bounded candidate policy. Keep DTOs, filters, counts and native mapper. |
| 10 | Native admin permission, settings, diagnostics, test search, synonyms and index operations; Persian RTL resources. |
| 11 | Versioned index and atomic read alias switch only after baseline and change catch-up; retain prior generation for synchronized rollback. |
| 12 | Circuit breaker, hard timeout, lag/readiness gates, SQL fallback, security and load limits. |
| 13 | Optional sampled aggregated analytics with redaction, retention and no synchronous write on search; click/conversion tracking requires separate API approval if new contracts are needed. |
| 14 | Review all phases, relevance and P95 benchmarks, isolation, fault injection, real SQL/ES provider integration and release checklist. |

Security and fallback gates apply before any live routing, even if hardening is scheduled for phase 12.

### Candidate and consistency invariants

Only a complete bounded hit set may be composed with SQL. Retrieve cap + 1 in a consistent Elasticsearch snapshot; overflow, timeout, partial shards, missing generation or excessive lag cause whole-request SQL fallback, never silent truncation. Preserve score order via a bounded relational candidate representation (prototype against SQL Server provider; avoid parameter explosion, N+1 and unbounded in-memory sorting). Count and conjunctive facets must reflect the same SQL-filtered candidate set. Empty terms and unsupported modes stay on SQL. Preserve native discount/profit/bestseller/frequently-purchased semantics and explicit sorts. Product visibility and related-field visibility must be checked before results, counts or suggestions are exposed; omit unsafe related text from the initial projection if necessary. SQL revalidation prevents stale positive visibility but cannot recover new documents missing from the index; freshness gate and reconciliation remain mandatory.

Index updates read committed current source state and use a durable monotonically ordered version/fence, not wall-clock timestamps alone. Deletions require versioned tombstone semantics and must not be resurrected by delayed work. Rebuild uses a durable catch-up watermark, validation, atomic alias swap and safe rollback. Never keep a SQL transaction open while calling Elasticsearch. The existing inbox local transaction can only stage work. If native backlog persistence or atomic capture cannot be extended without schema/Core changes, request explicit scope approval first.

### Verification and release

Provisional targets (not measurements): ES p95 <50 ms, suggestions API p95 <200 ms, product search API p95 <300 ms, healthy index lag <10 seconds. Benchmark on representative data and concurrent load, including broad queries that trigger fallback. No cross-store/ACL leakage or incompatible contract changes are acceptable. Tests: disabled/no configuration, invalid HTTPS input, certificate mismatch, missing credentials, cancellation and outage, isolated private dependency loading, real server compatibility; later index rebuild/concurrency and storefront SQL/ES parity.

Pre-commit static review of this checkpoint: scope limited to new provider module; no Core, OData, StorefrontApi, Messaging, solution, CI, schema, existing settings or generated-output edits. No endpoint or query routing. Build, restore, automated tests and live connection were not run per repository-owner instructions; dependency loading and API signatures require verification. This is a draft foundation, not a deployable feature.

## Approval boundary

Before edits to Core/native components, schema, shared solution/build/CI or another module, present exact files, alternatives, compatibility risks and verification plan and obtain explicit approval per AGENTS.md. Storefront integration will be a separately scoped adapter change. Existing API contracts cannot change without approval.


## Phase 2/3 implementation checkpoint

The explicit version-1 schema lives in Indexing/Mapping/ProductIndexSchema.cs. It uses strict dynamic mapping, language-scoped product documents, exact case-sensitive SKU/GTIN/MPN keyword fields, separate compact normalized names, token/phrase text, bounded edge-prefix analysis (2–20 characters) and a separate lower-priority Persian stemming field. No stopword removal in the primary analyzer: short retail names, quantities and qualifiers must remain searchable. Longer prefix terms must use full text, not a truncated prefix token. Description analysis strips HTML. The official 8.19 stemmer supports Persian; the chosen client 8.19.29 targets net10.0 with Elastic.Transport and Elastic.Esql dependencies, confirmed from NuGet metadata. Real _analyze results and restored module dependencies remain unverified.

Native reuse: ProductQueryExtensions.ApplyStandardFilter supplies published/non-system scope; ProductIndexProjection selects scalar fields directly from SmartDbContext, no lazy-loaded entities or customer context. It reuses StringExtensions.NormalizePersianText and NormalizePersianSearch for the names, preserves raw identifiers and reads explicit nonhidden Product localized properties for the requested published language. The source includes base text as well as current-language text to match the existing normalized search semantics, with deterministic distinct values. Product visibility, store mapping and related IDs are non-authoritative hints. Category/brand text and tags are intentionally deferred until their visibility and token-level authorization can be proven. Related IDs alone must not be used as an authority for filtering or exposed to users. No price or stock is duplicated. Product descriptions and keywords can be used for matching only when configured/approved; no snippet or raw source exposure.

ReadPageAsync is a keyset page reader (maximum 500 products, bounded relationship reads and localized text/row budgets, fail rather than truncate) scoped to one language. Its caller must supply a durable positive version and a consistent committed SQL snapshot; the reader itself does not establish a transaction or assign versions. Unpublished, deleted and system products are not projected; phase 5 must remove/tombstone them on change and reconcile missing documents. Language/store policy changes also require invalidation. DocumentId is productId:languageId within an independently isolated tenant index. Tenant-specific names, snapshot coordination, bulk writes and index activation are not implemented here. No external network requests or SQL writes are introduced.

Verification matrix for the next checkpoint: real SQL Server translation of scalar/relationship projections; published/unpublished, deleted, language and store cases; base plus translated name, hidden translation, exact identifiers including leading zeros and Persian digits; no cross-language matches; same page ordering and over-limit failure; strict ES mapping and source serialization; Persian/Arabic letters, half-space, digits, compound names, mixed-language, prefix >20 and phrase/stemming relevance via _analyze and actual indexed queries. The compact name field supports whole compact-name equality and prefix use; arbitrary compact substring behavior is not yet implemented. Long/oversized fields (including normalized name keyword limits) or incomplete projections must prevent readiness rather than silently lose data.

Static review: only provider-owned files touched; no native/Core/StorefrontApi/Messaging/schema/solution changes and no routing. Build, tests, restore, SQL queries and Elasticsearch requests were not executed. The projection and schema are an implementation checkpoint, not a finished or deployable index.


## Phase 4 — inactive baseline build primitives

Native reuse audit addendum:
- Core/Platform/Search/Indexing/SeekingIndexDataSegmenter.cs uses a 500-row seek segment, but holds an in-memory cursor and does not expose cancellation, language scope or persisted checkpoint. Extend the existing provider-owned ProductIndexProjection with a fixed upper ID bound rather than duplicate the native product domain or register an incompatible native segmenter. Verify sparse IDs, deletes, empty pages, high-water boundaries and SQL Server translation.
- Core/Platform/Search/Indexing/IndexInfo.cs contains LastAddedDocumentId and status, but the registered IIndexingService is a no-op; IndexInfo lacks generation/language/version ownership and optimistic concurrency. Do not treat it as a durable multi-instance checkpoint.
- BonakMarket/Threading/DistributedLock/IDistributedLockProvider.cs is reused for local admission. DistributedSemaphoreLockProvider.cs uses AsyncLock, which is process-local. ERP/Infrastructure/ErpOperationLock.cs uses a SQL Server session application lock but belongs to ERP, not shared infrastructure; do not take a dependency or copy the lock. Durable cross-instance fencing must be designed and approved before enabling execution.
- Reuse the official client transport for strict schema JSON and Bulk NDJSON. No new HTTP client/dependency. Source checked against Elastic.Transport 2.0.1 ITransport, RequestConfiguration, StringResponse and ApiCallDetails; see https://www.elastic.co/guide/en/elasticsearch/client/net-api/8.19/transport.html and https://www.elastic.co/docs/api/elasticsearch/v8/operation/operation-bulk. Runtime verification remains outstanding.

ProductIndexProvisioner generates a new concrete index name containing a trusted tenant namespace, mapping schema version and random generation ID. It requires explicit acknowledgement and primary shard acknowledgement; never creates aliases or adopts an ambiguous generation. ProductIndexBulkWriter sends at most 500 documents per page, split into <=4 MiB UTF-8 NDJSON requests, with a 30-second per-request deadline. It checks item count, identity, concrete index, version, status and error flag, and reports only document ID/status for failures. No automatic retries. Read and write connection timeout defaults are separated; each provisioning/bulk request further overrides its deadline. External version type is strict; an equal/older write conflicts, and a conflict cannot be counted as success. If a write is ambiguous or partially failed, the cursor must not advance; do not replay different payloads at the same version or blindly accept 409. Durable exact-payload replay/verification or a newly fenced source version is required before production retry.

ProductIndexPageRunner reads one bounded language page under a short serializable SQL transaction, commits/disposes it before external writes, and returns a cursor only after all chunks succeed. Serializable isolation may block competing catalog writes; verify SQL Server query plans, lock contention and consider configured snapshot isolation before production. A fixed high-water product ID prevents endless scanning on new inserts. Exhausting a baseline page does not certify index freshness. Catch-up and validation remain mandatory.

Trusted deployment-only configuration additions (no secret values in git):
- BonakMarket__Search__Elasticsearch__IndexNamespace: a unique lower-case ASCII namespace for an independently isolated tenant/database (1–40 letters/digits/hyphens).
- BonakMarket__Search__Elasticsearch__ProvisioningApiKey: dedicated generation-creation key scoped to that tenant namespace.
- BonakMarket__Search__Elasticsearch__IndexingApiKey: separate writer key restricted to concrete tenant generation patterns; must lack auto_configure/create_index/manage and alias rights. The existing ApiKey remains the read/probe key. A missing writer/provisioner key fails closed, never falls back to the read key.
- Multi-tenant configuration binding, privilege verification, generation ownership and inspection of matching cluster index templates (which could attach aliases or override settings) remain rollout gates. The writer checks the configured namespace before sending data. These primitives are internal and have no controller, task, alias or automatic caller.

Phase 4 is partial: durable generation/language cursor, cancellation/resume across process restarts, cross-instance ownership fencing, safe replay, refresh/validation, operational history and native scheduled task registration are not implemented. Do not schedule this runner or enable the engine until these and phase 5/11 safety gates are met. No DB schema or other module edits were made. Review cases: wrong index or ID in response, missing/partial items, 409/429/503, malformed response, oversized payload, cancellation, ambiguous create/write, sparse/deleted rows, concurrent jobs, privilege isolation, and no SQL transaction during network I/O. Build, restore, tests and real Elasticsearch/SQL requests were not run as instructed.
