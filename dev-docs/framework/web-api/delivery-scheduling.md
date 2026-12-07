# Delivery scheduling

Delivery scheduling extends the existing native shipping method and order lifecycle. No separate module, payment provider, repository, message broker or Redis capacity store is required.

## Native reuse audit

| Requirement | Native source | Decision | Verification |
|---|---|---|---|
| Shipping eligibility and rate | Core/Checkout/Shipping/Services/ShippingService.cs; StorefrontApi/Services/CheckoutOptions.cs | Reuse native shipping quote; schedule belongs to store and native method ID. | Checkout session, address/quote regression tests. |
| Checkout state | StorefrontApi/Services/CheckoutDraft.cs, CheckoutDraftStore.cs, CheckoutSessionState.cs | Extend existing draft and state; no new checkout store. Reuse existing SQL application lock. | CheckoutSessionContractTests; stale revision, failure recovery and multi-replica tests. |
| Calendar and capacity | Core/Checkout/Shipping/Scheduling | Native DeliveryTime represents an estimate, not dated capacity. Add five core entities, conditional SQL updates and version checks. | DeliveryCalendarTests, DeliverySlotReconcilerTests, DeliveryReservationSqlTests. |
| Order placement | Core/Checkout/Orders/Services/OrderProcessingService.PlaceOrder.cs | Inspect/claim/confirm in the native transaction; nullable promised window snapshot. | SQL rollback and commit tests; actual end-to-end placement still required. |
| Cancellation and dispatch | Core/Checkout/Orders/Services/OrderProcessingService.cs; Shipment | Extend cancel/delete after persistence and retain native scheduled repair. Actual shipment timestamps are unchanged. | SQL cancellation and dispatched rejection tests; concurrent shipping test required. |
| Payments | StorefrontApi/Services/OnlineCheckoutPolicy.cs; PaymentGateway/Providers/OnlinePaymentProviderBase.cs | No changes to payment providers or release gates; confirmed allocations survive unpaid orders. | Existing payment regression tests and released online placement smoke test. |
| Admin and history | Web/Areas/Admin/Controllers/ShippingController.cs, OrderController.cs; OrderNote | Reuse permissions, store scope, existing order grid, date editor, pagination and internal order notes. | Store authorization, Razor build, UI and reschedule tests. |
| Scheduler | Core/Platform/Scheduling; ITask, ITaskStore | Two native tasks: expire/reconcile and rolling slot refresh. | Task registration/execution verification. |
| Schema and locale | SmartDbContext, FluentMigrator, SmartDbContextDataSeeder.cs | Extend native schema and English/Persian resources. | Fresh install plus migration/rerun on isolated SQL Server. |

## Model and lifecycle

- DeliverySchedule: one policy per store/method; active flag, optional required selection, lead time, local booking horizon, hold timeout, time zone and configuration version.
- DeliveryWeeklyRule: local weekday, start/end minute, capacity. DeliveryScheduleException: local date closure or replacement windows. Rules must not overlap. The end may be 24:00. An exception replaces the weekly rules for its entire local date.
- DeliverySlot: persisted UTC start/end, capacity, allocation count and active flag. The unique schedule/start/end key preserves identifiers. Configuration changes disable retired windows, preserve existing allocations, and prevent overlapping replacement windows from selling the same capacity twice.
- DeliveryReservation: one row per order GUID; Held, Confirmed, Released or Expired. A hold reserves one order place; a version check prevents stale mutations. No PaymentPending state.
- Order retains nullable slot ID, UTC bounds and original time zone, separate from actual shipment timestamps. Order notes record rescheduling, administrator ID and reason. Native notes are not an immutable audit log.

Slot allocation is a conditional database update; release and move are transactional. Move locks the two slot IDs in ascending order. No automatic replay of ambiguous database writes. A valid hold retains its agreed window until expiry, even if a subsequent rule change closes it to new sales. A repeated hold does not extend its expiration. The existing native order transaction claims and confirms the hold without adding capacity a second time; rollback restores the original hold. Pending payment does not release a confirmed allocation. Cancellation/deletion releases only undispatched capacity, after native persistence; the cleanup task repairs failures or caller-owned transaction cases. Rescheduling pending/processing, undispatched orders updates capacity, reservation, tracked order and internal note in one serializable transaction; totals, payment status and inventory are unchanged.

## Materialization and availability

Configuration save validates rules and reconciles slots in the same transaction. The native refresh task runs every five minutes; the expiry/repair task runs every minute and handles up to five keyset batches of 100 rows per transition, advancing past individual failures within each run. GET availability, admin calendar and reschedule views read persisted slots, with booking cutoff/horizon applied to selectable slots. Selection uses the authoritative atomic allocator, not a preliminary capacity count. Newly opened or previously blocked windows may appear on the next successful refresh. No separate cache or hosted service.

SQL Server is the currently supported scheduling provider. Unique indexes, capacity/window and reservation-state check constraints guard the core invariants. Query indexes support slot and order reservations and promised start dates. Do not delete confirmed/order-linked history. Terminal provisional retention remains an explicit operational policy decision.

## Storefront API

Base: /api/storefront/v1/checkout/sessions/{id}

- GET /delivery-slots: returns windows grouped by local date, UTC offsets and time zone, required flag and current selected hold.
- PUT /delivery-slot: accepts revision and deliverySlotId; returns updated checkout session.
- DELETE /delivery-slot?revision=...: releases the current hold; returns updated session.

Existing customer/store permissions, cart/address validation and native shipping quote are authoritative. CheckoutSessionState computes the delivery step together with existing steps. Effective address or method changes invalidate selection; repeating the same address/method with a hold or replaying the same current reservation preserves it without resetting payment or advancing the revision. A prepared review with an expired hold requires restart. Selection and draft saves use separate transactions, serialized by the existing SQL session lock; the next authorized mutation resolves an orphan hold by owned GUID. Exact ID/version is required for review and placement. Draft/hold failure injection and cross-process concurrency still need testing. Existing native payment/eligibility restrictions remain unchanged.

## Administration

Shipping method edit links to per-store calendar configuration: weekly windows, closures, overrides, lead time, horizon and hold timeout. Calendar and reservations views reuse existing permissions and store scope; reservations are paged in SQL. Order list filters by promised start date in the administrator's time zone (inclusive dates) or slot ID. Order detail exposes the promised window and reschedule link for eligible orders.

The legacy MVC checkout is not extended with a slot selection UI. Required scheduling fails closed in native order placement; do not activate required scheduling while unsupported customer purchase channels are offered. Historical recovery and recurring orders do not inherit today's booking requirements. This deployment limitation must be verified before activation. Native PSP code is unchanged.

## Verification and release

- Targeted command: dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj --filter "FullyQualifiedName~DeliveryCalendarTests|FullyQualifiedName~DeliverySlotReconcilerTests|FullyQualifiedName~DeliveryReservationSqlTests|FullyQualifiedName~CheckoutSessionContractTests|FullyQualifiedName~OfflineCheckoutContractTests"
- SQL fixture uses BONAK_DELIVERY_TEST_SQLSERVER only when explicitly configured for a local disposable SQL Server database. Tests cover capacity contention, idempotency, versioning, swap rollback, confirmation/cancellation, rescheduling, check constraints, read-only availability and repeated cleanup.
- Runtime build/test, migration rerun, Razor/RTL/Persian date editor, native checkout channels, scheduler execution and cross-process/failure-injection tests have not been verified. No application database was migrated by this implementation/review. Existing migration version IDs are preserved because developer environments may have applied them.
- Existing native Git blobs retain their original BOM, line ending and final-newline style to minimize review noise; several are stored as LF on develop. Verify working-tree CRLF per AGENTS.md with git ls-files --eol in the developer checkout. No repository-wide formatting or attributes changes.
