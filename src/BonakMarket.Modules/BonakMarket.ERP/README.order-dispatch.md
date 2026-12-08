# Explicit native order dispatch

The existing ERP scheduler now processes a maximum of five explicitly queued orders per tick, each in a fresh DI scope. No automatic scan of historical paid orders, no Core/Checkout/Storefront or Messaging changes, no new dependency, table or migration. The existing company application lock, native order guard, provider preparation, ErpSyncRun journal and native GenericAttribute evidence are reused. The approved caller resolves the company/source/store from authorized configuration and verifies historical sale-unit mapping, ERP request date, payment and commercial eligibility before calling ErpNativeOrderQueue.EnqueueAsync. Only paid, non-deleted, non-cancelled simple orders with linked customer/product IDs are eligible. Uses ActionType 1 and ERP defaults; no invoice, receipt, discounts, tax or settlement is automatically created. Source-specific defaults must be verified before opt-in. The provider EnableOrderWrites must be enabled.

## Durable lifecycle

- Enqueue builds a minimal request from current native data (no personal contact data, raw payload or financial amount), validates the provider without HTTP and reserves the native OrderGuid globally in the existing journal with status Queued. The date, route revision, connection ID/version, external customer and aggregate quantities are persisted atomically with the fingerprint.
- The worker selects only Queued. Under the existing company lock it re-resolves the route, checks its pinned version, rebuilds and checks the fingerprint and exact native identities/quantities. Changed data, disabled route or changed configuration fails closed to ReviewRequired before submission. A busy company is skipped. Infrastructure failures before intent can be retried on a later tick.
- A serializable compare-and-set changes Queued to Pending before HTTP. Only one successful transition can submit. Existing standalone order creation is blocked by the same global correlation guard. No external HTTP is executed inside a DB transaction. ReportedSuccess/ReviewRequired are completed by the existing journal. A process failure after Pending, even before HTTP, is deliberately uncertain and must not be automatically replayed.
- WithdrawAsync only changes a Queued row to Withdrawn; it never cancels an ERP order. The original GUID remains reserved, so withdrawal or validation failure does not implicitly authorize a new submission. Operator recovery needs an explicit separately designed procedure. Pending, ReviewRequired, ReportedSuccess, Reconciled and Withdrawn are not picked by the worker.

The native Messaging module's local inbox consumers explicitly forbid external HTTP inside their transaction. This is the ERP-owned external dispatch step, not a second general message broker. No atomic producer/checkout event or Inbox registration is added. A trusted caller may enqueue after authorization and verified data; this is not yet a full transactional outbox integration. Native order changes after last validation and before HTTP cannot be ruled out without a checkout lifecycle fence. Do not enable for uncontrolled order edits; monitor and reconcile. The read-back service and Admin order reconciliation continue to work after submission.

## Native reuse audit

| Requirement | Native source | Decision | Verification |
|---|---|---|---|
| Scheduling | ERP Tasks/ErpSynchronizationTask.cs, Services/ErpCustomerRetryRunner.cs | Existing native scheduled task, bounded fresh scopes | queue-only selection and no external effect before intent |
| Durable dispatch | ERP Services/ErpSalesWriteJournal.cs, Domain/ErpSyncRun.cs, Core/Common/Domain/GenericAttribute.cs | Extend existing intent/status and evidence; no separate queue table | serializable claim, crash after Pending, global duplicate |
| Mapping and order eligibility | Core Order/OrderItem, ERP ErpNativeOrderGuard and ErpCatalogApplicationPolicy | Reuse exact native IDs and quantity mapping | changed order/source/quantity rejects |
| External effect | ERP VaranegarSalesWriteProvider and ErpHttpClient.PostOnceAsync; Messaging README | Reuse one-shot external POST outside transaction; no local inbox HTTP | uncertain outcome never retries |
| Authorization | Trusted application caller, native ERP order reconciliation | Explicit enqueue/withdraw methods; no new public API or implicit scan | server-side store scope and operator UI verification |

Build, isolated SQL Server tests, real non-production ERP contract verification and operator activation walkthrough remain required. No live ERP request or schema change was performed.
