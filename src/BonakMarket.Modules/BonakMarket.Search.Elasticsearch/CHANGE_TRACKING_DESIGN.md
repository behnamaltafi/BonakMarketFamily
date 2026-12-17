# Source change coverage — SQL Server Change Tracking proposal

**Current handoff:** [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md) and
[FINALIZATION_AUDIT.md](FINALIZATION_AUDIT.md) supersede earlier checkpoint status,
page limits, every-window sweep and unregistered-selector statements below.
The following historical design/checkpoint notes are retained for context.

Status: initial design retained for rationale. Explicit user approval was given for source implementation and DBA preparation, not execution. See the implementation delta below and CHANGE_TRACKING_SETUP.md.
Source checkpoint: 626c601e84cde6ef93102e1f12178c4cbaa3447e.
The customer selector remains unregistered; Enabled remains false.
No database access, migration, restore, deployment, build or test performed.

## Native Reuse Audit

Inspected the feature branch, not the default Smartstore branch. Root AGENTS.md,
dev-docs/framework/platform/hooks.md and the following native sources determine
ownership. Native commerce stays authoritative in Core; Elasticsearch owns only
derived search projection, capture coverage and coordination. No ERP adapter,
new business tables, native API or replacement catalog service is proposed.

| Requirement | Native source and symbol | Decision and gap | Verification |
|---|---|---|---|
| Tracked product saves | src/BonakMarket/Data/HookingDbContext.cs, SaveChangesInternal; Indexing/Capture/ProductSearchChangeHook.cs and SearchChangePublisher.StageAsync | Reuse transactional pre-save Outbox. New identity keys, suppressed hooks, ExecuteUpdate/ExecuteDelete/raw SQL are not comprehensively captured. | Tracked edit, new identity insert, rolled-back save, bypassed hook, direct SQL update/delete. |
| Native import | src/BonakMarket.Core/Catalog/Products/Import/ProductImporter.cs, ProcessProductsAsync, DbContextScope(minHookImportance: Important, deferCommit: true), ImportBatchExecutedEvent<Product> after scope | Reuse Important hooks. Import event after scope is an optional notification, not a durable atomic source checkpoint. Do not add a second importer or promise all rows are represented by one event. | New, update, duplicate, partial/failed import, relation changes. |
| ERP and external stock jobs | src/BonakMarket.Modules/BonakMarket.ERP/README.md, catalog application/stock policies | Read-only documentation review confirms opt-in catalog writes and external SQL ownership are supported. Actual all-path ERP source inspection remains incomplete. Track only committed native source fields, not ERP staging. No new ERP dependency. | Draft creation/publication, applied price/stock, native mapping, direct SQL job, disabled writers. |
| Product projection | Indexing/Mapping/ProductIndexProjection.cs, ReadPageAsync, ReadChangesAsync; src/BonakMarket.Core/Catalog/Products/Extensions/ProductQueryExtensions.cs, ApplyStandardFilter | Reuse current SQL projection, published/non-system filter and tombstones. No duplicate business fields. | Published/unpublished/system/deleted/physically removed, per-language mapping. |
| Related ownership | ProductReferenceChangeHook<TEntity>, ProductCategory/Manufacturer/Localization/StoreMappingSearchChangeHook; native entity sources below | Reuse the old/new product-owner semantics. CT on surrogate keys alone cannot recover old owner. Extend derived coverage with a narrow provider-owned identity cache and unresolved-change fence. | Delete, reparent, hidden/system changes, group transitions, PK reuse, cascade. |
| Queue and version fencing | SearchWorkStore.MarkDirtyAsync, SearchIncrementalStore.CompleteAsync, SearchBuildStore.Owned, SearchGenerationStore.StageBatchAsync, ProductIndexPageRunner | Reuse the same dirty queue, rowversion, lease, common/retained cohort, external version, refresh and acknowledgement. Source CT version is not an ES external version. | Concurrent Outbox and CT, duplicate capture, rollback, crash/retry, candidate replacement, late ES write. |
| Release gate | ActiveGenerationReadiness, SearchPublicationStore, SearchBacklogGate | Extend the existing conservative gate with source coverage evidence. Do not activate automatically; SQL scope remains authoritative. | Invalid retention, disabled CT, changed source version, dirty work, active lease, publication pending. |

Default-branch search is not proof that CT/CDC is absent on develop. The
connector cannot enumerate the entire feature tree or inspect installed SQL
metadata in this review. Complete the actual target branch discovery and DBA
capability inspection before implementation.

## Why Change Tracking, not only a timestamp or CDC

- UpdatedOnUtc cannot prove deletes, all relation changes, or writes that do
  not maintain timestamps. Keep it out of the correctness protocol.
- CT identifies committed changed primary keys and change versions, including
  deletes, without storing full row history. Use current native values to
  project the latest document.
- CDC can expose old/new values for relationships, but log capture is asynchronous
  and introduces capture-instance/agent/retention/edition operational dependencies.
  A CDC high-water LSN alone does not establish that all current SQL changes
  have been captured. Consider it only if CT plus owner mapping is measured
  unsuitable.
- A transactional trigger could record deleted/inserted owners directly, but
  extends every native write transaction and creates native deployment coupling.
  Do not add triggers as a workaround for the approval gate.
- CT requires explicit database/table enablement and suitable retention.
  Microsoft recommends snapshot isolation for consistent version validation,
  change enumeration and source joins. CT does not supply previous non-key
  column values. See official references below.

## Proposed minimum source table scope

Verify actual physical names, schema, primary keys and column mappings against
the deployed EF relational model and database before any DDL. No assumed dbo
schema. All following native entities inherit integer identity Id (see
src/BonakMarket/Domain/BaseEntity.cs). The two mapping tables have explicit
Table attributes in the source.

| Native entity / expected table | Source | Relevant fields / owner |
|---|---|---|
| Product | src/BonakMarket.Core/Catalog/Products/Domain/Product.cs | Id directly identifies product; name, short description, meta keywords, SKU, GTIN, MPN, published/deleted/system/visibility and restriction flags. Initially track all Product changes to avoid missed field changes; benchmark price/stock-only churn. |
| ProductCategory / Product_Category_Mapping | src/BonakMarket.Core/Catalog/Categories/Domain/ProductCategory.cs | Id -> ProductId, CategoryId, IsSystemMapping; old and new product owners, including transitions in/out of non-system projection. |
| ProductManufacturer / Product_Manufacturer_Mapping | src/BonakMarket.Core/Catalog/Brands/Domain/ProductManufacturer.cs | Id -> ProductId, ManufacturerId; old/new owner. |
| LocalizedProperty | src/BonakMarket.Core/Platform/Localization/Domain/LocalizedProperty.cs | Id -> EntityId only for Product key group and Name/ShortDescription/MetaKeywords; language, hidden state, key group and value transitions. Never copy LocaleValue or unrelated translations into capture metadata. |
| StoreMapping | src/BonakMarket.Core/Platform/Stores/Domain/StoreMapping.cs | Id -> EntityId when NamedEntity.GetEntityName<Product>() matches; old/new owner, StoreId/entity type transitions. |

Published language set is checked by existing native Language query in
readiness/publication (src/BonakMarket.Core/Platform/Localization/Domain/Language.cs).
Language changes block current incompatible generation; they do not authorize
new schema/language rollout. ACL records, prices, inventory, category and
manufacturer names and order tables are not separately indexed by this version
of ProductIndexProjection; actual authorization, pricing, stock and filters
remain native SQL. If a future projection adds fields, update this allowlist
and coverage signature before activation. Product price/stock writes may still
produce CT Product events; do not silently suppress them until verified.

## Proposed design — precise bounded scope

1. Read-only capability check in the search module: inspect EF table metadata,
   actual CT enablement, minimum valid versions, current version, database
   snapshot-isolation state, retention and narrowly scoped read permissions.
   No arbitrary table/user input, no credentials/logged SQL parameters, no
   automatic DDL. A missing/unknown capability is an explicit not-ready state.
2. Separate DBA-approved deployment step: enable database CT with initially
   proposed seven-day retention and automatic cleanup, snapshot isolation if
   not already enabled, then CT on exactly the five verified tables. Start
   without TRACK_COLUMNS_UPDATED to reduce metadata overhead; measure the
   cost of full Product changes. Seven days is a proposal, not a measured
   outage guarantee. Do not change READ_COMMITTED_SNAPSHOT, triggers, PKs,
   business columns, native entities, or existing native migrations.
3. Provider-owned durable metadata (new FluentMigrator source only, separate
   approval): SearchCaptureCheckpoint per index namespace and source/coverage
   epoch, and SearchReferenceOwner keyed by namespace, fixed source kind and
   row Id. Store only relevant positive ProductId ownership (plus coverage
   marker and rowversion if needed), not search text, price, stock or personal
   data. Preserve the existing SearchIndexWork queue; no second work queue.
   Actual schema names, unique keys, indexes and migration version require
   review before coding.
4. Bootstrap with customer routing off. Begin a new coverage epoch. Build a
   complete identity map and capture baseline from a controlled quiescent
   source or another independently proven consistent initialization protocol.
   Keep the existing generation(s) and rebuild/catch-up path; never mark
   coverage complete merely because a CT start version was recorded. On a
   live/bounded bootstrap, changes observed while enumerating must be replayed
   and missing owner evidence handled as below. Existing index content is
   not evidence of the source identity map. Initial controlled maintenance
   window is preferred to an unbounded snapshot.
5. Native scheduler processes bounded CT windows sequentially in dedicated
   scopes. Read CHANGE_TRACKING_MIN_VALID_VERSION for every source and obtain
   CHANGE_TRACKING_CURRENT_VERSION in the same short snapshot transaction as
   CHANGETABLE and current source joins. Resolve the product directly or
   union the current eligible owner with the persisted prior owner. An update
   can move an existing PK to another product or change whether it is in scope;
   a delete can have only the PK. Do not infer the old owner from a current
   join. Unknown previous ownership, unexpected operation, missing history
   or reset is an explicit coverage fault, not an ignored row. Do not
   record unrelated entity text/IDs in the owner map.
6. Durably stage mapped IDs into SearchWorkStore.MarkDirtyAsync and update
   owner state/checkpoint in the same SQL transaction. Do not call ES in this
   transaction. Preserve native Outbox capture; duplicate IDs coalesce via
   existing revisions/rowversion. A retry must reread and restage only from a
   committed checkpoint; a conflict rolls back the entire batch. Coordinate
   source capture and indexing through the existing lease/namespace or a
   reviewed short CAS fence. Capture before acknowledging a source version.
7. Bound windows without losing equal-version rows. Initial implementation
   should use a complete capped snapshot window (cap+1 detection across all
   tables) and never advance the whole version if any table overflows.
   If overflow occurs, stay native and require a separately reviewed bounded
   durable paging protocol before enabling under that workload. A paged
   protocol must retain per-table last version and key, handle same-version
   ties, revalidate retention on every page, and account for CT coalescing
   later changes beyond the captured upper version. It must not claim a
   historical row image from a later source join. Do not hold an unbounded
   snapshot or skip rows just to meet a time limit.
8. Independent ingestion/application evidence. CapturedThroughVersion means
   all tracked changes through the validated window have been staged (not
   indexed). The existing acknowledged dirty revisions and generation cohort
   prove application only after refresh and full batch success. A coverage
   fault invalidates both readiness and publication. Resolve an unknown owner
   by an explicit fenced full SQL+index reconciliation with a rebuilt identity
   map and replayed CT changes; require proof of a stable source boundary or
   conservative fall back until the source is stable. A successful sweep alone
   is not evidence that later or coalesced changes were covered.
9. Readiness and publication check the verified coverage epoch, current
   tracking capability, retention, drained capture watermark, all native
   outbox/inbox/dirty queues, lease, active generation and language/schema
   fences. Initial conservative rule: current CT version equals captured
   version, within the same read snapshot, and all required work is
   acknowledged. If unrelated tracked tables advance the database version,
   measure fallback or add a separately reviewed per-table coverage check;
   do not weaken the fence. Recheck after candidate retrieval. Changes after
   the final SQL check remain a read-time race, not a guarantee of linearizable
   search. Customer visibility and price/stock remain in SQL.
10. On retention gap, disabled tracking, TRUNCATE/reset, DB restore/failover
    with ambiguous lineage, permission loss or coverage-signature change:
    block routing/publication; do not jump the cursor to current. Require
    explicit reinitialization/reconciliation. Version monotonicity alone
    cannot prove database identity after restore; operational restore fencing
    and environment identity are mandatory. Do not reset the existing
    Elasticsearch external-version counter or delete retained indexes.

## Operational and performance verification

- Verify deployed SQL Server edition/version, snapshot-isolation support,
  transaction-log/tempdb/version-store pressure, retention cleanup and
  actual application database principal. DBA grants only necessary SELECT
  and VIEW CHANGE TRACKING on the approved source tables; runtime principal
  has no ALTER rights. No automatic privileged connection.
- Test native write transaction rollback, hard/soft delete, cascade, row
  reparent A -> B, hidden/system/locale/entity-type change, PK reuse,
  inserts/deletes between poll windows and same CT version spanning multiple
  tables. Assert both old and new owners are processed or coverage blocks.
- Test source changes during bootstrap/scan, retention cleanup between
  windows, snapshot isolation disabled, CT off/on, TRUNCATE, restore,
  permission denied, crash before/after staging, concurrent nodes, CAS loss,
  repeated staging, dirty ack loss, partial ES refresh and alias rollback.
- Benchmark representative native imports and ERP writes, price/stock churn,
  CT table growth, lock waits, application CPU, SQL plans, scheduler progress,
  backlog age, full sweep duration and fallback percentage. Compare native
  baseline. No fixed latency or availability guarantee until measured.
- Validate real SQL Server + Elasticsearch integration, build/tests and
  release gates on a disposable environment. Existing scheduler remains
  opt-in and customer search stays native during rollout.

## Original approval scope (approved for source implementation)

Approve only the following: (a) module-only read-only capability probe and
CT capture coordinator; (b) additive provider-owned checkpoint and reference
owner metadata via FluentMigrator; (c) separately administered database-level
Change Tracking and snapshot-isolation settings and CT enablement on the
five exact verified native tables listed above, with retention and permissions
review. No native C# modification, business schema/PK changes, Core/OData/ERP/
Identity/Storefront contract changes, triggers, CDC, index deletion, CI change
or actual production DDL execution is implied. Present exact verified DDL and
rollback/disable plan before running anything. If approval covers source
implementation only, leave actual enablement to the DBA. The user executes
build and tests. A failure to verify prerequisites leaves feature non-releasable.

## Official SQL Server references

- https://learn.microsoft.com/en-us/sql/relational-databases/track-changes/track-data-changes-sql-server
- https://learn.microsoft.com/en-us/sql/relational-databases/track-changes/work-with-change-tracking-sql-server
- https://learn.microsoft.com/en-us/sql/relational-databases/track-changes/enable-and-disable-change-tracking-sql-server
- https://learn.microsoft.com/en-us/sql/relational-databases/system-functions/changetable-transact-sql
- https://learn.microsoft.com/en-us/sql/relational-databases/track-changes/manage-change-tracking-sql-server
- https://learn.microsoft.com/en-us/sql/relational-databases/track-changes/work-with-change-data-sql-server

## Implemented source checkpoint

Commits 41eb7698, c32356a8 and 1d45851a4 implement the approved provider-only
metadata, fixed EF source allowlist, read-only CT reader, snapshot coordinator,
scheduler and fail-closed readiness/publication gates. DBA DDL templates and
recovery procedure are in CHANGE_TRACKING_SETUP.md. No CT enablement or
migration ran. Design delta: a stable paged bootstrap proves the complete
eligible owner map at the captured CT version, so a missing prior eligible
owner can mean an unrelated/new row; any related-table change (even if both
owners are absent) imposes a mandatory later full sweep to cover intermediate
owners from coalesced changes. Initial cap is 500 changed source rows total;
overflow is terminal, not paged. Each bootstrap page is 500 owners. Explicit
environment configuration with a fresh epoch is required; no new admin
mutation or public API. Existing serializable lifecycle/readiness transactions
only read CT metadata (enumeration uses Snapshot). The database identity
signature is an enablement/shape fingerprint, not proof of restore lineage.
Conservative fallback and maintenance-window costs remain unmeasured.

Pre-commit review: no source-table DDL in FluentMigrator, no native module
changes or dependency additions. Fixed identifiers are escaped from EF
metadata, CT versions and limits are parameters, no source text copied,
checkpoint rowversion plus unique key fence concurrent capture, no ES calls
during snapshot. Existing SearchWorkStore and acknowledged revision protocol
reused. Admin fields and failure labels have en-US/fa-IR keys and hints.
Build, migration and all CT/ES integration tests remain unexecuted.

## Resumable capture continuation

The initial 500-row whole-window limitation above is superseded by
[CHANGE_TRACKING_PAGING.md](CHANGE_TRACKING_PAGING.md). Four additive
checkpoint columns, 500-row keyset pages, fixed upper bound, per-source
cursor and atomic staged dirty work allow larger windows without advancing
the committed version prematurely. The prior overflow fault can resume only
with valid retention/signature. Every finished window now requires a later
full sweep, even if product-only or empty, due to possible coalesced transient
keys. No native DDL, activation or runtime test executed.
