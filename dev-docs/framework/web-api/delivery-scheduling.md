# Delivery scheduling — implementation phases 1–3 (foundation)

Base: develop at 47c501f6369efbf10309dfe68567121580a9fc10. The feature is not exposed or enabled.

## Native reuse audit

| Requirement | Native source | Decision and gap | Verification |
|---|---|---|---|
| Store and method eligibility | Core/Checkout/Shipping/Domain/ShippingMethod.cs; Shipping/Services/ShippingService.cs; native Shipping admin | Extend: booking is associated with a store and a native method, not a second shipping provider. RuleSet and rate calculation remain native. | Store/method eligibility and no-rate-change integration test (pending). |
| Date and capacity | Core/Checkout/Shipping/Domain/Shipment.cs, OrderProcessingService.DeliverAsync; Core/Checkout/Attributes/Domain/CheckoutAttribute.cs | New scheduling domain: Shipment.DeliveryDateUtc means actual delivery; attributes do not model allocation. | Date-window, capacity, concurrency tests (pending). |
| Checkout selection | StorefrontApi/Services/CheckoutDraft.cs, CheckoutSessionState.cs; Controllers/CheckoutSessionsController.cs | Extend existing session, revision and native order GUID; no parallel checkout. OfflineCheckoutEligibility rejects active checkout attributes. | Session ownership, stale revision, reset tests (pending). |
| Order persistence | Core/Checkout/Orders/Domain/Order.cs; OrderProcessingService.PlaceOrder.cs | Extend with immutable UTC snapshots; order placement transaction is the future commit boundary. | Rollback and idempotent confirmation tests (pending). |
| Payment and cancellation | Core/Checkout/Orders/Services/CheckoutWorkflow.cs, OrderProcessingService.cs, OrderProcessingService.PlaceOrder.cs | Extend native lifecycle; payment pending must never be treated as ordinary expiry. Post-commit OrderPlacedEvent is not an atomic commit hook. | Callback, recovery, cancellation tests (pending). |
| Admin and localization | Web/Areas/Admin/Controllers/ShippingController.cs, Shipping views; native shipping permissions and core seeder | Extend existing admin in a later phase; no new UI or permissions in phase 1. | Permission, localization and validation tests (pending). |
| Persistence | Core/Checkout/SmartDbContext.Checkout.cs; Core/Migrations/20261128203000_AddressGeography.cs | Reuse SmartDbContext and FluentMigrator, not EF migrations. | Fresh install, migration rerun and provider integration (pending). |

## Model rules

- Capacity is number of orders. One schedule per store/method, one delivery window per order. No shared cross-method capacity in this phase.
- Weekly and override times are integer minutes from local midnight (end exclusive; 1440 allows midnight next day). Date exceptions replace the entire day's weekly rules; a closure is exclusive, with zero minutes and capacity.
- A slot is identified by its UTC start/end and schedule. Existing booked windows must not be rewritten. Order snapshots are separate from the actual shipment timestamp.
- Order GUID is globally unique in the reservation table; retries and future slot swaps must reuse the row. CustomerId is a logical ownership identifier, not a cascading customer FK. The reservation's order FK and the order's slot FK are restrictive to preserve history.
- No schedule is seeded or enabled. Configuration validation and all writes must be introduced through the scheduling service. Never expose raw entity CRUD.
- Pending payment is a protected state. The reservation service uses conditional database updates in a transaction and does not rely on a process-local lock.

## Remaining work

Checkout session integration, external payment protection/recovery, admin permissions/resources/UI, order display, targeted relational tests. No database update or build has been executed through the connector. Review provider schema alignment before enabling the feature.

## Implemented primitives

- DeliveryCalendar builds and validates candidates, applies date overrides, excludes insufficient lead time, and converts local time to UTC. The booking horizon is 1–90 local days, reservation timeout 1–120 minutes, and ambiguous/invalid local-time boundaries are skipped. NUnit calendar cases are added but not executed.
- DeliveryReservationService uses a fresh native context per hold/release, atomic slot counter updates, a unique order GUID and version-checked state transitions. A repeated hold does not extend expiry; switching a live hold uses an explicit version-checked atomic replacement. An insert race can surface a database uniqueness conflict, with the entire transaction rolled back. Callers must re-read before retrying.
- Only Held allocations may be released or expired by these primitives. Neither Confirmed nor PaymentPending can be released through them. Native shipping eligibility and authenticated customer/store scope must be established by the future checkout adapter; no controller exposes this service yet.
- No database migrations have been applied. No build, calendar test, or relational concurrency test has been executed through the connector. Do not deploy or enable the feature before remaining integration and verification.

## Persisted slot reconciliation and replacement

- RefreshAsync uses a serializable native context transaction; slots are reused by their unique schedule/start/end key. Rules that disappear deactivate future slots. Existing allocations are preserved. A capacity reduction below current allocations disables the window rather than rewriting the counter. An obsolete allocated window blocks overlapping replacement windows until its allocations are released or the window ends.
- TryReplaceHoldAsync preserves the original expiry (or shortens it to the new start). It locks both slot rows in ascending ID order, then conditionally updates the reservation version. Failure rolls back both counter changes. Store, customer, method, order GUID and current version are checked. Configuration mutation must participate in the same consistency boundary before the feature is exposed.
- Added five reconciliation unit tests; still not executed. Native confirmation and cleanup are implemented in the following phase; external payment integration remains pending. A serialization/deadlock conflict must be surfaced as retryable by the future adapter, not treated as an automatic successful reservation.

## Native order placement and cleanup

- ProcessPaymentRequest carries an optional reservation ID/version, bound to the stable order GUID, authenticated customer, store and native shipping method. Required schedules reject missing selections in native validation. A valid hold is honored until expiry even if a rule change disables new bookings. Existing recurring and historical paid recovery paths do not inherit today's new selection requirement; recovery of an allocated external payment is not released.
- Inside PlaceOrderAsync, the existing database transaction claims the versioned hold before payment and snapshots the promised UTC window on Order. After the order obtains its ID, the same transaction confirms the allocation without incrementing capacity again. A rollback undoes both changes. This path is intended for native offline placement only; do not activate scheduling for any external payment or alternate checkout channel until its pre-payment and recovery gates are audited and integrated.
- Native ITask/ITaskStore cleanup handles at most 100 expired holds and 100 cancelled/deleted, undispatched orders per run. It never releases a PaymentPending allocation or an already dispatched order. Version and status predicates prevent double release. Release after native cancellation is eventual (next successful scheduled cleanup), not a change to the native cancellation transaction.
- No runtime build, migrations, or tests have been executed. The online release gate remains unchanged.

## Storefront adapter (native offline path)

- GET /api/storefront/v1/checkout/sessions/{id}/delivery-slots refreshes the current native method's windows; PUT and DELETE /{id}/delivery-slot select or clear a versioned hold. These paths are subject to existing checkout permissions, owned address and current native shipping quote checks. No independent cart, price or shipping provider is introduced.
- Draft holds reference native allocation ID, slot and version. Address/shipping changes and draft abandonment release only the matching provisional version; the scheduler cleans orphaned/expired holds. Changing the slot clears payment and prepared review. Checkout session and review DTO additions are additive, and order detail exposes immutable UTC snapshots.
- Scheduled checkout supports only the existing audited offline payment names (CashOnDelivery and Prepayment), subject to the existing native provider implementation checks and offline operator switch. Do not change the online release gate. All external settlement and native MVC integration remain unreleased; no schedules are seeded or activated. Draft and reservation writes use separate transactions; stale or failed draft saves may leave an orphaned hold until expiry, but cannot oversell capacity. Multi-node draft consistency and provider concurrency require targeted relational verification before production enablement.

## Native admin configuration

- A versioned full configuration is validated and persisted through IDeliveryScheduleConfigurationService under the same serializable transaction as slot reconciliation. Weekly rules and date exceptions are replaceable configuration; booked windows and reservations are preserved. Time zone changes are blocked while future allocations exist. A native shipping method with a schedule cannot be deleted through shipping admin.
- Shipping method edit links to the delivery calendar for an authorized store. The controller reuses Shipping Read/Update/Create/Activate permissions, inherited admin antiforgery, existing store mappings, localized labels/hints, and the native date editor. It supports add/remove windows, closures and overrides, explicit save, and up to 100 upcoming persisted slots with allocated/remaining capacity. Activation requires the existing SQL Server offline checkout switch; an explicit notice warns against enabling for unsupported checkout channels.
- Reservation inspection/rescheduling UI, native browser checkout and external payment recovery integration still need implementation. Build, migration and SQL Server integration verification are not yet executed.

## Order display and verification

- Order captures the original schedule time zone alongside UTC bounds, so historical display does not depend on later schedule changes. The native admin order shipment tab and Storefront order detail expose the promised window separately from actual shipment timestamps.
- Added authenticated endpoint/input contract tests, offline payment candidate tests and opt-in SQL Server tests for last-slot races, idempotent release/versioning, atomic swaps and native transaction rollback/confirmation/cancellation. The SQL fixture is restricted to local SQL Server, creates a uniquely named disposable database only when BONAK_DELIVERY_TEST_SQLSERVER is explicitly set, and does not apply or mutate an application database.
- Targeted command: dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj --filter "FullyQualifiedName~DeliveryCalendarTests|FullyQualifiedName~DeliverySlotReconcilerTests|FullyQualifiedName~DeliveryReservationSqlTests|FullyQualifiedName~CheckoutSessionContractTests|FullyQualifiedName~OfflineCheckoutContractTests". No tests were executed in this session; the local execution environment has no dotnet executable, and no CI check was observed on the prior branch head. SQL Server migration rerun, Razor build, cross-process checkout and full payment integration remain verification/release gates.

## Revision: order-owned delivery lifecycle

- Native reuse: OrderProcessingService.PlaceOrder.cs and the existing post-placement payment API remain authoritative. OnlinePaymentProviderBase.ProcessPaymentAsync creates Pending orders; bank handoff happens after the native order commit. Scheduling must never depend on the PSP or payment status. The existing provider release and eligibility gates are unchanged.
- Held, Confirmed, Released, Expired are the only persisted states. The native transaction locks the slot and advances the held reservation version, then attaches the order and confirms it in the same commit. A rollback restores the original hold. No new PaymentPending state is necessary. Since this feature branch has not been deployed or migrated, the unused enum value is removed; do not apply this assumption to an already deployed schema without reconciliation.
- Scheduling availability and administration are gated on SQL Server, not EnableOfflineCheckout. Native confirmation and provider eligibility still use the existing independent checkout gates. The legacy MVC checkout must not be used with required scheduling until it supports selection; this is a deployment prerequisite, not a bypass.
- Prior notes describing PaymentPending and the offline-only scheduling gate are superseded by this revision. Tests need execution; no database change is applied.

## Reservation consistency hardening

- Reuse the existing GuestCartSqlLock SQL Server application-lock implementation for all checkout draft mutations, including confirm; reload customer generic attributes after acquiring it. No Redis or second checkout store. Draft and allocation commits remain separate, but the next authorized mutation resolves the allocation by owned order GUID, repairs a lost draft reference on selection, or releases the orphan on restart/abandon. Review and placement still require the exact persisted ID/version. This needs multi-replica and failure-injection tests; no claim of atomic draft/allocation commits.
- Native CancelOrderAsync and DeleteOrderAsync attempt capacity release after successful persistence, using the existing versioned release service. A caller-owned transaction or release error defers to the existing cleanup task. No payment callback or inventory retry is introduced.
- SQL Server capacity/window and reservation-state check constraints protect persisted invariants; EF mappings cover fresh installations. Migration uses existence checks and fails on invalid existing data. Verify actual provider schema and migration rerun before release. Allocation includes the schedule version in its conditional update. Deadlock/unique-conflict response mapping and confirmed-order rescheduling are still pending.

## Conflict responses and additional verification

- The three delivery selection endpoints now map expected version/constraint/lock conflicts using the native data provider predicates, and transient database errors to a retry-required 503. No automatic replay of ambiguous writes is performed. Configuration conflicts also return a localized validation error. Checkout mutations outside these three endpoints retain existing error handling.
- Selecting a new window releases the caller's expired hold before checking capacity (including a retry of the same full window); a concurrent expiry task is treated as success only after observing the terminal state. SQL tests now assert that negative/over-capacity counters are rejected and a confirmed order with pending payment keeps its capacity until cancellation. These tests are added but not executed.

## Confirmed order rescheduling

- Reuse OrderController's Order.Update permission and native ApplyCustomerFilter store scope, OrderNote, and the existing slot allocator. DeliveryRescheduleController exposes a native admin page linked from the order shipment tab. No customer-facing order mutation or payment integration is added.
- The service accepts a confirmed reservation version and only allows pending/processing, undispatched orders, same store and same original schedule. New capacity, old release, reservation version, order UTC/time-zone snapshot and internal localized OrderNote with actor/reason are one serializable transaction. No totals, payment status or inventory adjustments. Conflicts require reload; no blind retry. Historic notes are native editable order notes, not an immutable audit log.
- Verify concurrent shipping/cancellation, stale version, full target, rollback, permissions and localization in targeted tests before release. No runtime tests executed in this commit.

## Native order grid and rescheduling tests

- OrderListModel and OrderController.OrderList extend existing server-side query/grid paging, with optional scheduled start date range and slot ID. Dates use the existing admin date picker and admin time zone; the exclusive upper boundary is converted from the next local midnight. The optional hidden-by-default column shows the promised local window using its stored time zone. Existing aggregates follow the same filtered query.
- Extended the SQL Server transaction test to cover a full target, successful move, stale version, internal note, unchanged amount/payment status, shipped/cancelled rejection and release of the moved allocation. No test execution yet.

## Operational delivery views

- Reuse the native admin shipping method configuration route, Order.Read and Shipping.Read permissions, customer/store scope, date editor and IPagedList/pagination tag helper. Calendar shows one local day, slot capacity and remaining places. Reservation list filters by native slot ID, order ID and allocation status, pages in SQL (50 rows), and links visible orders to the existing order edit screen. No parallel order list or scheduling entities were added. Calendar refresh currently uses the existing transactional materializer; optimizing rolling generation and full UI verification remain pending.
- These are read-only operational views; confirmed rescheduling remains on the existing order detail link with Order.Update. No customer data beyond identifiers is exposed here. Build/Razor and relational query translation are not yet verified.

## Review refactor: state and capacity

- Reused native OrderQueryExtensions.ApplyCustomerFilter semantics for shipping configuration store choices, not just operational pages. Repeated identical address/method selections are no-ops, preserving a valid hold. CheckoutSessionState owns step/completion decisions; an expired prepared review explicitly requires restart. A single endpoint error handler replaces repeated delivery catches. The adapter skips unsupported providers and drafts that cannot have allocated capacity.
- Reservation allocation, release and slot swap reuse private helpers with caller-owned transactions. A configuration version is the policy concurrency token; no duplicated individual setting comparisons are needed. Slot-first deterministic update ordering, version predicates and database constraints are preserved. No new layer or dependency. The existing shared SQL checkout lock remains consistent for all draft mutations; using two lock schemes depending on a mutable schedule would introduce races. This is a deliberate native checkout consistency change and requires regression testing with scheduling disabled.
- Legacy browser checkout still has no selection UI; required schedules fail closed. Do not enable required scheduling while that checkout channel is offered to customers; a channel deployment gate remains to be verified. No payment release gate changed.

## Review refactor: read-only availability

- Customer availability and both admin calendar/rescheduling reads no longer reconcile or write slots. GetBookableAsync uses persisted slots and filters the current lead time and local horizon. Selection no longer prechecks a materialized list; the native conditional allocator is authoritative. Configuration save still reconciles in its transaction.
- Reuse the native ITask/ITaskStore scheduler to refresh active schedules every five minutes. New horizon windows and overlapping windows unblocked by release may therefore become visible on the next successful refresh; existing windows are checked against the clock on reads and writes. No Redis, cache, additional table or new hosted service. An unavailable scheduler can delay availability, not grant extra capacity. Verify task registration and refresh execution before enabling the feature.

## Review refactor: native hooks, contracts and data access

- Rescheduling updates the tracked Order and saves it together with OrderNote in the existing serializable transaction, so native order SaveChanges hooks are not bypassed. Slot/reservation conditional updates remain explicit and transactional.
- DTOs introduced for delivery scheduling now use one public type per file. New implementation class CheckoutDeliveryService follows the existing non-NRT implementation convention; contracts remain nullable enabled. Visible admin filter models and hints are localized. Cleanup/refresh logs now include the allocation/schedule ID and native exception logging.
- Added explicit indexes for reservation-by-slot, reservation-by-order and promised order start; corresponding EF mappings agree with the guarded FluentMigrator indexes. Existing migration version IDs are preserved because this review cannot prove that no developer environment has already applied them. No schema update executed.
- A relational test verifies read-only availability excludes disabled windows without mutating their status. No runtime tests executed. No automatic history deletion is introduced: terminal provisional retention and operational volume need an explicit policy; confirmed/released order history must be preserved.
