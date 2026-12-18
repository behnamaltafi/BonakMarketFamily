# Final source review (draft, not approved for production)

Baseline: develop merge base 6efef3c77dd4de2c39792479c40c10c66c1e01ce.
Reviewed final implementation checkpoint: 5b55f33bf2f452a5efa7b4078cc13649c56b86ce.
Current operational instructions: [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md).
Source inspection only. No build, restore, tests, SQL, migrations, deployment or Elasticsearch operations executed. Customer routing remains disabled.

## AGENTS.md review

| Rule | Source and result |
|---|---|
| Ownership and approval | Elasticsearch owns optional index lifecycle, provider diagnostics and synonym policy. Commerce remains in Core; Storefront composes IDs into native SQL. Earlier branch contains six Storefront changes (candidate bridge, queries, facade, search notes). The follow-up explicitly approved Storefront execution fallback in ProductCatalogQueries and CatalogFacade with targeted tests. No Core/Identity/Messaging/CI/generated edits in the follow-up. Review of all native write paths is not complete. |
| Native reuse | Actual branch sources reviewed: SearchBuildStore, SearchGenerationStore, SearchPublicationStore, native SettingFactory keys, Messaging outbox/inbox status, ProductCatalogQueries, CatalogFacade, StorefrontCandidateQuery, native hooks and permission/resource conventions. Relevant dev-docs reviewed. See README Native Reuse Audit entries. Default-branch search is not evidence of absence; full cross-module discovery remains incomplete. |
| API compatibility | No HTTP DTO or endpoint changed in phase 14. Existing Storefront candidate integration uses trusted scope, native SQL filters and null fallback. Actual serialization, authorization, filtering, facets and ranking parity have not been run. |
| Localization | Four admin models now have LocalizedDisplay plus label/hint keys in both module catalogs; posted names and BindNever preserved. Validate runtime resources and Razor rendering. |
| OOP, naming and formatting | Independent analytics/ranking types split; internal selector nullable contract and version fence added; existing documentation retained. CRLF written for edited files; repository connector cannot execute git ls-files --eol, so whole-branch working-tree EOL compliance is not certified. Review remaining implementation types for nullable/format conventions during local build. |
| Database | Approved provider-only FluentMigrator source adds SearchCaptureCheckpoint and SearchReferenceOwner; no EF migration or native source DDL executed. No destructive downgrade; migration/install/uninstall/reinstall behavior must be verified on an isolated SQL Server. |
| Tests and release | Seven executable fallback unit-test cases were added in the approved follow-up; the scenario matrix below remains a verification specification, not a passing test result. User runs build/tests. Do not activate or merge as production-ready before release gates pass. |

## Findings corrected in phase 14

- Candidate results now carry confirmed generation, publication epoch, acknowledged batch version and requested language; the final readiness check rejects a changed version or role ABA.
- A paused ScanComplete candidate no longer stops retained generation synchronization; common and retained cursors are fenced separately and common sweep restarts before promotion.
- Admin display metadata, field hints, English XML documentation, and independent type placement corrected.
- Approved follow-up: classified optional-query execution failure falls back once across list, price ranking, suggestions and facets. Existing native scope, paging, filters and API contract retained; mapper stays outside retry. Seven unit-test cases added, not executed.
- Publication reservation and dispatch now share fresh native processing policy and full cohort evidence checks after refresh.
- Bounded sequential reconciliation can process up to three fast batches in the existing incremental time slot; active readiness explicitly rejects an outstanding lease. The cap and freshness throughput remain unbenchmarked.
- Approved CT capture source: two additive module tables, snapshot CT reader, old/final owner work, stable epoch bootstrap, later-sweep boundary, scheduler integration, publication/readiness gate and localized admin status. No activation, DDL execution or CT integration validation.

## Open release blockers

| Priority | Finding | Required resolution and scope |
|---|---|---|
| P0 — runtime verification | The selector is registered and activation requires the default-off deployment gate, both admin permissions, explicit confirmation and readiness. Native SQL remains authoritative. | Verify real authorization, anti-forgery, disable, settings disarm and fallback. Keep deployment gate closed until all release checks pass. |
| P0 — runtime verification | Deferred SQL fallback implemented in the approved ProductCatalogQueries and CatalogFacade scope; classified EF translation and SQL syntax/complexity/parameter errors retry the native read once. | Verify real SQL Server translation/error categories, native paging, all three API paths, security and cancellation. A native retry failure propagates. No timeout/permission/general SQL retry. Repeated classified query failures can still increase SQL load; benchmark and evaluate circuit feedback before activation. |
| P0 | Outbox hooks cannot capture all catalog writes (identity-generated products, suppressed hooks, direct SQL); repeated reconciliation is not a global source watermark. | Verify import, ERP, related/localized changes and source freshness with actual write paths. Prefer existing tracked native hooks; See [CHANGE_TRACKING_DESIGN.md](CHANGE_TRACKING_DESIGN.md) and [CHANGE_TRACKING_SETUP.md](CHANGE_TRACKING_SETUP.md). Reader, checkpoint/owner migration source, coordinator, scheduler and coverage gates implemented; CT is not enabled on the database. Verify actual ERP/import paths, stable initialization, source enablement and integration. A durable 500-row keyset page replaces the total-window cap; verify large same-version imports, coalescing between pages, retained history and crash/retry. A new or invalidated projection fence requires a later full sweep; ordinary windows reuse established coverage. Strict current CT equality can still reduce readiness under sustained writes. See [CHANGE_TRACKING_PAGING.md](CHANGE_TRACKING_PAGING.md). Do not assume the database supports it. No claim of ten-second direct-SQL lag. |
| P0 | Ambiguous dispatched publication with unchanged/unexpected aliases remains blocked; request could execute late. | Follow [PUBLICATION_RECOVERY.md](PUBLICATION_RECOVERY.md) in an isolated maintenance window. Real cluster/operator validation remains required. Never clear intent blindly or replay mutation. |
| P1 | Same schema and language snapshot required across retained roles; changing published languages or mapping may block rebuild. | Use the documented offline namespace rotation in RELEASE_CHECKLIST.md; online cross-schema rollback is not supported. Verify the maintenance procedure before rollout. |
| P1 | Serializability and refresh can be expensive: source projection, queue checks and readiness before/after candidate query; one-minute native scheduler and up to three sequential bounded batches per cooperative incremental slot. | Measure SQL plans, lock waits, ES refresh cost, sweep duration, admission/fallback under load, and complete-candidate SQL P95. No production performance guarantee. |
| P1 | SQL-only rowversion migrations, native module install/reinstall and private assembly load order unverified. Retained records and no-op Down must not be treated as a safe reinstall proof. | Test clean/upgrade install, module disable/enable, uninstall/reinstall, dependency packaging and migration history on disposable environment. |
| P1 | No actual SQL/ES or customer API integration tests executed. | Run release build, regression suites and real ES 8.19/SQL Server checks before enabling. Verify app uses native localized error contract and has no ACL/store leakage. |
| P2 | Analytics are sampled local process aggregates, not persistent business/search-term analytics. | Existing opt-in design acceptable for operational diagnostics; persistent or click/conversion analysis requires separate scope. |

## Regression verification matrix (not executed)

| Area | Scenarios and expected result |
|---|---|
| Compatibility | Module absent, flags disabled, selector missing, invalid configuration: existing native search, suggestions and facets unchanged. |
| Customer security | Store/customer ACL, unpublished/deleted/system products, language, stock, category/brand and price filters: native SQL remains authoritative for results and counts. No hidden product text in response. |
| Search quality | Persian/Arabic characters, half-space, exact SKU, numeric terms, fuzzy matching, directional synonyms, unsupported terms and empty/overflow candidate sets. Confirm intended ranking versus native semantics. |
| SQL execution | EF Core 10 JSON collection parameter and rank groups on actual SQL Server; search paging, price sort, conjunctive facets and fallback after classified optional-composition failure. Caller cancellation must propagate. |
| Lifecycle | Bootstrap, build, replace, retained-only update, candidate pause/resume, cancellation, stale claim, expired lease, dirty revision races, atomic alias swap and rollback. New common sweep required before publish. |
| Recovery | Timeout before/after dispatch, SQL confirmation failure, late request, stale operation ID, malformed/multi-target alias, concurrent publication and recover. No double mutation. |
| Freshness | Outbox/inbox pending or terminal failure, newly inserted catalog row, bypassed hooks, direct SQL, old sweep start/recent finish, refresh failure, schema/language drift, changed batch and ABA while reading. Fall back safely. |
| Performance | Three failures open circuit, single half-open probe, 16 in-flight cap, cancellation vs timeout, no retry storm, refresh fan-out and SQL contention. Benchmark P50/P95/P99 end-to-end under representative load. |
| Admin | Read/configure/operate permissions, unauthorized POST, antiforgery, explicit confirmation, stale version, both languages, model binding and hint rendering. |
| Deployment | Restore private dependencies, compile Release and Razor, apply module migrations in disposable SQL Server, install/reinstall behavior, scheduler, credential least privilege and TLS. |
| Analytics | Default disabled, sampling, ring rollover, no raw identifiers/terms, lock contention, separate diagnostic/customer channels, percentile bounds and restart. |

## Release decision

DRAFT / NO-GO for production. Static corrections do not certify runtime behavior.
Keep CustomerRoutingAllowed=false and Enabled=false until recorded release
verification passes. No PR merge, deployment or customer activation is implied.
See FINALIZATION_AUDIT.md for final source changes and RELEASE_CHECKLIST.md for
the handoff, fixture execution and operator-controlled release.

Source paging follow-up: source checkpoint 63433d47 adds four provider-only columns and a bounded sequential capture loop. Admin progress and both locale catalogs updated. No native or shared project change. Runtime provider verification and availability benchmark remain open; no customer activation.

Provider-owned isolated NUnit test project now covers CaptureWindow state transitions; existing native test projects and CI are unchanged. Test source added, not run. SQL/ES provider integration remains a release gate.
