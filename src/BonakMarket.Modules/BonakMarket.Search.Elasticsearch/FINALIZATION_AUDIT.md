# Final source follow-up — captured projection fence

Native Reuse Audit before changes: reuse provider-owned capture checkpoint,
existing SearchBuildStore.Owned lease/version CAS, ProductIndexPageRunner
serializable native projection, SearchWorkStore dirty revisions, native
scheduler and coverage gate. Do not copy native catalog logic, add a new
queue or change Core/Storefront/ERP contracts. Add only a provider-owned
boolean with additive FluentMigrator (prior capture metadata scope).
Read dev-docs/framework/platform/database-migrations.md and
dev-docs/framework/web-api/native-reuse-audit.md; existing lifecycle callers
reviewed at 85187c98. Full ERP write-path discovery remains incomplete.

| Requirement | Reused source | Decision | Verification |
|---|---|---|---|
| Avoid needless full sweeps | CaptureCoordinator, CaptureWindow, CaptureCoverageGate | Establish captured projection fence once, require full later sweep after upgrade/maintenance, not every window | Continuous product changes, multi-page window, reparent, transient insert/delete |
| No intermediate projection | ProductIndexPageRunner.ExecuteAsync | Verify exact current closed CT checkpoint before and after the same serializable source read; no ES call if drift | Concurrent CT/source writes, lease loss, partial languages, delete/reinsert |
| Normal capture lag | SearchBuildStore.Owned, baseline/incremental coordinators | Release owned lease without advancing cursor/dirty ack; refund retry count, retain external version | Repeated lag, existing failures, lost lease, cancellation, retry higher version |
| Native maintenance | Existing CT-disabled scheduler | Invalidate established epochs before unfenced read in same transaction; future capture requires full sweep | Disable, reenable, old epoch, interrupted transaction |
| Capture throughput | Existing 30s capture slot | Up to eight sequential pages; enough for five source checks in a fast tick | Actual SQL plans/lock contention, large imports, budget |

A stable captured boundary at L allows writes only from that source state.
Between L and U, no uncaptured intermediate owner can reach ES. A coalesced
row moved past U is staged by a later window before projections resume.
At a stable final boundary, old and current reference owners are sufficient;
dirty work and version-fenced refresh/ack still gate customer results.
No claim of historical row images or linearizability. If SQL source changes
after the last read, subsequent capture and the live gate reject lag.
Current CT equality remains intentionally strict; sustained writes may
defer index processing and native fallback remains necessary. The previous
conservative sweep policy is retained for old epochs until the new fence is
established and a full sweep begins after its version. All hosts must be
upgraded/fenced together. CT unavailable with configured capture defers
writes, not retries; disabling CT deliberately allows maintenance but
invalidates publication evidence. No automatic changes to SQL settings.

No build, test, migration, SQL or ES operations executed. No production
approval. Real-provider verification is essential for the projection fence,
particularly CT metadata under the caller serializable transaction and
owner-map/dirty work consistency across capture windows.

## Product-only column-mask optimization

Reuse ProductSearchChangeHook's existing indexed-field allowlist (now shared
as ProductIndexFields), actual ProductIndexProjection and ApplyStandardFilter.
No price/stock computation is copied. Read SQL's documented SYS_CHANGE_COLUMNS
through CHANGE_TRACKING_IS_COLUMN_IN_MASK with model-derived parameterized
column names; only a non-null update mask with all relevant physical columns
verified noncomputed and absent can skip dirty work. Unknown mappings, masks,
inserts/deletes and disabled tracking stay conservative. Product column
tracking remains a DBA opt-in on the already-approved Product source table;
no application DDL. Capture signature includes the enabled mode and field
mapping; changing it requires a fresh epoch.

A crucial carryover rule: a row coalesced above U can hide an earlier indexed
change from the next window's mask relative to U. ProductColumnMaskSafe is
false until a complete window reaches the live version; the following window
stages all product keys while lagged. Existing rows default false. The source
version observed by the final page is monotonic within a valid epoch, so
if it equals U no earlier page could have deferred a row beyond U. The first
bootstrap is a stable complete boundary. Optimization requires the projection
fence too. A skipped product row still advances only the normal page cursor;
no bypass of source coverage or publication. Verify same-key name update then
later price-only update crossing U, null masks, inserts/deletes, column mode
changes and real SQL Server query semantics. No runtime tests executed.

## Explicit release activation

Reuse the existing global Enabled setting, native setting factory, existing
Configure/Operate permissions, anti-forgery POST and ActiveProductGenerationSelector.
Register the actual selector through DI, but check a separate trusted
deployment gate (CustomerRoutingAllowed, absent/false by default) on every
customer policy read. No activation performed. The new dashboard action
requires both permissions, explicit confirmation, enabled native task and
processing settings, current coverage/sweep and confirmed active alias.
Saving processing settings disarms routing. Disabling remains allowed with
the release gate closed. Saved enabled state is not a readiness result; every
request still rechecks evidence, cancellation, circuit and native fallback.
Only an administrator following passed staging verification may open the
deployment gate. No Core/API contract or external settings change.
Tests: absent/invalid/false gate, enabled/disabled policy, permissions,
antiforgery, incomplete readiness, stale alias, settings disarm and native
fallback. No tests run. The new EF10 query-filter check uses the declared
filter collection and rejects inherited entity mappings for mask optimization.

Additional review fixes: only one established capture epoch per namespace;
establishing a new epoch invalidates others in the same SQL transaction, and
maintenance invalidates mask carryover evidence too. A still-lagged closed
window may use the remaining bounded scheduler slot to catch up. Admin
publication hint now includes recorded projection fencing. Added provider
regression test sources for fence/mask state, deployment gate, literal/numeric
query policy, scoped synonyms, candidate/alias/bulk response validation and
circuit admission. Tests are not executed. No shared test project modified.

Real-provider opt-in test sources added in the provider-owned test project:
the SQL fixture calls the actual extracted CT page reader against a uniquely
created table in a dedicated preconfigured BonakSearchTest_ database,
including 1,200 same-version rows, later coalescing, irrelevant mask carryover
and delete; the ES fixture uses the actual provisioner, mapping, bulk writer,
refresh and candidate reader against an isolated generated fixture namespace.
Both require explicit environment opt-in; no production DB or index is a
fixture. Existing tests and solution/CI unchanged. No execution performed.

## Final metadata and operational review

Probe now validates the physical single non-null int primary key against the
quoted model key using SQL Server catalog metadata; composite or mismatched
keys fail closed. Epoch invalidation constructs its optional exclusion predicate
only when the epoch exists. RELEASE_CHECKLIST.md is the current release handoff,
including offline namespace rotation for incompatible schema/language changes.
No runtime results or production authorization are asserted.
