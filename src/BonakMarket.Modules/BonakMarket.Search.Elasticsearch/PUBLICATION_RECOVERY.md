# Recover an ambiguous Elasticsearch publication

Status: operator procedure for staging validation; not an automated repair and not a production certification.

## Preconditions

Use an authorized administrator with the module's Operate permission and a designated Elasticsearch administrator. Preserve the SQL coordinator, concrete generations and audit evidence. Do not delete an index, restore an older coordinator, reset SourceVersion, clear PublicationOperationId in SQL, or enable customer routing to work around a pending operation.

## Normal recovery (no maintenance mutation)

1. Read the module dashboard. Record the namespace, coordinator generation, operation ID, target generation, source version, last confirmed active/previous generation and dispatch flag. Record IDs only, not credentials or product content.
2. Use the existing Recover POST with explicit confirmation and the observed operation ID. It is compare-and-set guarded. An undispatched operation may be abandoned. A dispatched operation may be confirmed only when both observed managed aliases equal the intended new pair.
3. If recovery succeeds, keep the customer route disabled. Let the existing scheduler complete a new common full reconciliation and re-run readiness checks. If the operation ID changed, reload the dashboard; do not reuse the previous ID.
4. If dispatched recovery reports unchanged, missing or unexpected topology, stop. A client timeout, missing alias or empty cluster pending-task list alone does not prove a request cannot arrive later. The existing code intentionally blocks both publication and rebuild.

## Escalated maintenance recovery

1. Take a documented maintenance window. Stop every BonakMarket application instance and worker capable of issuing managed alias mutations; prevent new processes or deployments from starting. Disable customer routing independently. Inventory all principals with alias mutation privileges, including prior deployments and external operators.
2. Establish exclusive cluster-side ownership. Revoke or fence old mutation credentials and terminate old connections/processes. Inspect the elected master, relevant cluster pending tasks and any in-flight requests, proxies or retries. A qualified cluster operator must independently establish that the old request cannot still execute; elapsed timeout and credential revocation alone do not prove this for requests already accepted. If that cannot be proven, keep the operation blocked and escalate.
3. Read the exact managed aliases and concrete generation metadata from the same cluster. Validate namespace, current schema, read-only unfiltered aliases, single concrete targets, and matching SQL intent. Do not use wildcard operations or assume an alias exists. Preserve a backup and record the observed topology and operator decision.
4. If the intended pair already exists, use the normal Recover procedure. If the topology is unchanged, an authorized cluster operator may choose a separately approved, explicitly planned offline completion of the intended transition, after proven quiescence. Use one atomic exact-target alias action, preserving the old active as previous, matching the durable intent. No index deletion, retry of an ambiguous request, unexpected topology repair or rollback to a third generation. This is an exceptional cluster maintenance operation, not an in-application automatic replay; review the exact action separately for the observed topology.
5. Verify both aliases independently and restart only the necessary host with customer routing still disabled. Use the existing Recover action for the same operation ID. SQL confirmation remains the sole path for role/epoch changes. If alias outcome or SQL confirmation is uncertain again, stop and repeat investigation, not mutation.
6. Restore least-privilege deployment credentials, re-enable approved scheduler processing, and require new common reconciliation and actual integration validation. Do not activate the customer route just because recovery completed.

## Staging verification

Exercise crash before dispatch, response lost after applied mutation, response lost before mutation, stale operation ID, concurrent recovery, changed alias topology, disconnected host, and old credential fence. Record actual cluster evidence and observed SQL role/epoch. Validate with the deployed Elasticsearch version and topology. No cluster or database operations were executed in writing this procedure.
