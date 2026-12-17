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
