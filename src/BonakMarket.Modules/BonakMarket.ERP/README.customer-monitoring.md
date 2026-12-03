# ERP customer monitoring — phase 7 (standalone)

## Scope
Only BonakMarket.ERP changes. No login, identity, registration, JWT, checkout,
Messaging, outbox/inbox, Core, public API or event subscriptions. No new
scheduler framework or job table. Reuses ErpSynchronizationTask and ErpSyncRun,
native paging, admin permissions and company SQL application lock. Requires
the phase 3 mapping migration and the new CustomerMonitoring migration.

## Retry behavior
An explicit customer lookup that reaches a mapping persists its attempt and a
15-minute crash-recovery deadline before performing reads. A successful lookup
ends the cycle, whether there are zero or multiple candidates. Only transient
errors (timeout, transport_error, HTTP 408, 429, 500, 502, 503, 504) schedule
another attempt, after 1, 2, 4, 8 and 16 minutes respectively. Six attempts total,
including the initial manual attempt. Delays are fixed policy minimums;
the native scheduler runs each minute and contention or downtime may delay them.
No automatic retry for bad configuration, authorization, malformed responses,
business errors, or cancellation. A fresh explicit lookup starts a new cycle.
Admin may cancel a queued retry; cancellation does not interrupt an active call.
A stale admin revision cannot cancel a newer attempt.

Only existing due mapping records are scanned (up to 10 per native task run,
after catalog staging). No scan of all customers, no automatic lookup on login.
Each retry uses a separate DI scope and validates source, route, native customer
eligibility and revision under the existing company lock. An obsolete source,
disabled connection or invalid native identity stops that cycle. Retrying never
calls create/update/delete or automatically links a candidate.
RequiresReview and PendingCreation cannot trigger automatic lookups. A read
interrupted by process termination can be recovered when due; at the attempt
limit the cycle is closed. Review-only lookup interruptions are closed on the
next explicit operation.

## Operation history
ERP Integration > Customer Mappings > History. The mapping list displays the
attempt count, next retry time and last error; existing lookup action starts a
new manual read. History has status filter, paging, correlation ID, timestamps,
row count, operation and safe error code. It covers explicit/automatic mapping
lookups and the create stage of the future explicit EnsureCustomerAsync call.
Manual link/unlink/reconcile retain existing last-review metadata, not a full
append-only audit trail. Read preconditions rejected before a mapping exists
are not recorded. Direct low-level customer provider calls are not audited here.

Customer creation persists PendingCreation and a Running history record before
the ERP write. Successful verified read-back records Succeeded. Uncertain
results record RequiresReview; process interruptions may remain Running until
explicit reconciliation/lookup. No write is retried by the scheduler.
No request or response body, phone, national code, token or password is stored
in the history. Default named HttpClient logging is disabled because OData URLs
contain customer identifiers. Review reverse proxy, tracing and ERP server
logging separately. No automatic history retention/purge is introduced.

## Native reuse audit
- AGENTS.md; data-access and migration documentation; existing
  ErpSynchronizationTask, ErpOperationRunner, ErpCatalogService/ErpSyncRun,
  ErpCustomerMappingService, admin permissions/localization and HTTP transport.
- Extend mapping state and existing execution table via FluentMigrator, not
  duplicate persistence. Existing product history and schedule are preserved.
- Reuse the native task and locking; retry policy is only for customer reads.
- Reuse native admin controller security, CSRF, permission checks and paging.

## Verification checklist (not yet executed)
Build .NET 10 solution; migrate fresh and existing SQL Server databases and
verify nullable legacy run columns/indexes and no duplicate migrations. Verify
the five automatic delays and exhaustion, success/NotFound/review stopping,
permanent failures, timeout, 429, cancellation, crash before/after HTTP,
concurrent manual/scheduled calls and stale revisions, source switch, disabled
route, missing native identity, lock contention, catalog schedule regression,
history filters/permissions/paging, and absence of PII in application logs.
Confirm create intent/verified success/unknown outcome histories, and assert
that no scheduler execution sends an ERP customer write. Test with synthetic
customers in staging only. No tests outside ERP were changed.
