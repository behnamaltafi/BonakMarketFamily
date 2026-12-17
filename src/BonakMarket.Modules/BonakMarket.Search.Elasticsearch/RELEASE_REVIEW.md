# Phase 14 — release review (draft, not approved for production)

Baseline: develop merge base 6efef3c77dd4de2c39792479c40c10c66c1e01ce.
Reviewed feature checkpoint: ac12c62020bc3b2d74b0f9855142577211da97ef.
Source inspection only. No build, restore, tests, SQL, migrations, deployment or Elasticsearch operations executed. Customer routing remains disabled.

## AGENTS.md review

| Rule | Source and result |
|---|---|
| Ownership and approval | Elasticsearch owns optional index lifecycle, provider diagnostics and synonym policy. Commerce remains in Core; Storefront composes IDs into native SQL. Earlier branch contains six Storefront changes (candidate bridge, queries, facade, search notes). This review does not alter them or attest to approval outside the recorded scope. No new Core/Identity/Storefront/Messaging/CI/generated files in phase 14. |
| Native reuse | Actual branch sources reviewed: SearchBuildStore, SearchGenerationStore, SearchPublicationStore, native SettingFactory keys, Messaging outbox/inbox status, ProductCatalogQueries, CatalogFacade, StorefrontCandidateQuery, native hooks and permission/resource conventions. Relevant dev-docs reviewed. See README Native Reuse Audit entries. Default-branch search is not evidence of absence; full cross-module discovery remains incomplete. |
| API compatibility | No HTTP DTO or endpoint changed in phase 14. Existing Storefront candidate integration uses trusted scope, native SQL filters and null fallback. Actual serialization, authorization, filtering, facets and ranking parity have not been run. |
| Localization | Four admin models now have LocalizedDisplay plus label/hint keys in both module catalogs; posted names and BindNever preserved. Validate runtime resources and Razor rendering. |
| OOP, naming and formatting | Independent analytics/ranking types split; internal selector nullable contract and version fence added; existing documentation retained. CRLF written for edited files; repository connector cannot execute git ls-files --eol, so whole-branch working-tree EOL compliance is not certified. Review remaining implementation types for nullable/format conventions during local build. |
| Database | Provider-only FluentMigrator source, no EF migration or schema edit during review. No destructive downgrade; migration/install/uninstall/reinstall behavior must be verified on an isolated SQL Server. |
| Tests and release | No executable regression tests added in this checkpoint; scenario matrix below is a verification specification, not a passing test result. User runs build/tests. Do not activate or merge as production-ready before release gates pass. |

## Findings corrected in phase 14

- Candidate results now carry confirmed generation, publication epoch, acknowledged batch version and requested language; the final readiness check rejects a changed version or role ABA.
- A paused ScanComplete candidate no longer stops retained generation synchronization; common and retained cursors are fenced separately and common sweep restarts before promotion.
- Admin display metadata, field hints, English XML documentation, and independent type placement corrected.

## Open release blockers

| Priority | Finding | Required resolution and scope |
|---|---|---|
| P0 | Startup intentionally does not register IActiveProductGenerationSelector; SearchAdminService forces Enabled=false. Existing native SQL remains authoritative. | Do not bypass this gate. Activate only after all readiness, authorization, runtime and performance gates pass. |
| P0 | StorefrontCandidateQuery falls back at candidate retrieval, but SQL executes later in CatalogFacade and ProductCatalogQueries. Deferred query translation/runtime failures after candidate composition are not covered. | Propose explicit Storefront-only scope: ProductCatalogQueries, CatalogFacade and targeted tests; retry only the original native read on classified optional-composition failures, preserve cancellation, permissions, ordering, pagination, facets and existing HTTP/error contracts. Requires explicit approval for that scope. |
| P0 | Outbox hooks cannot capture all catalog writes (identity-generated products, suppressed hooks, direct SQL); repeated reconciliation is not a global source watermark. | Verify import, ERP, related/localized changes and source freshness with actual write paths. Use native capture where possible; if native mutation points or CDC/schema are necessary, obtain explicit scope approval first. No claim of ten-second direct-SQL lag. |
| P0 | Ambiguous dispatched publication with unchanged/unexpected aliases remains blocked; request could execute late. | Verify exclusive alias ownership and define a quiesced, independently checked operator recovery procedure. Never clear intent blindly or replay mutation. |
| P1 | Same schema and language snapshot required across retained roles; changing published languages or mapping may block rebuild. | Define compatible projection/migration policy before cross-schema/language rollout; preserve fail-closed behavior. |
| P1 | Serializability and refresh can be expensive: source projection, queue checks and readiness before/after candidate query; one-minute native scheduler and bounded batches. | Measure SQL plans, lock waits, ES refresh cost, sweep duration, admission/fallback under load, and complete-candidate SQL P95. No production performance guarantee. |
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
Keep customer selector unregistered and Enabled=false. No PR merge or deployment
is implied. Obtain required approval for Storefront/native scope, finish verification
and record actual evidence before enabling customer traffic.
