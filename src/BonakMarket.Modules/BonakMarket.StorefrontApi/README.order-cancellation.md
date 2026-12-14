# Customer order cancellation

Phase 2, Storefront only. No Core, native MVC, OData, payment/ERP module, database schema, existing public API shape, or CI change. The previous discovery commit explains why a shared lifecycle boundary would be required for a stronger guarantee across all writers.

## API

- GET /api/storefront/v1/orders/{id}: existing allowedActions.canCancel is populated by the same conservative eligibility policy used for the mutation.
- POST /api/storefront/v1/orders/{id}/cancel: existing Orders permission, Bearer authentication, strict owner and store scope, no body, 200 with orderId and localized native orderStatus. An already-cancelled owned order returns the same status without executing cancellation again while enabled. No refund or gateway operation.
- 404 order_not_found: absent, deleted, other customer/store. 409 order_cancellation_not_allowed: state or evidence ineligible. 503 order_cancellation_unavailable: safety gate disabled or unsupported provider. Existing authentication/authorization errors apply.
- On an unexpected error or uncertain commit, read the current order before retrying. Do not retry native mutations automatically.

## Supported release scope

Only SQL Server, Pending order, Pending payment, NotYetShipped, native audited Cash on Delivery provider, positive order total, no created shipment, no recurring record, no wallet/gift card/redeemed or awarded rewards, no paid/refunded/completed or transaction reference evidence. Requires matching existing Storefront checkout placement evidence (order GUID, owner, store, payment method and amount). Historical MVC/imported orders lacking evidence, unsupported products/bundles, online or prepayment orders and processing/completed/shipped orders are deliberately excluded.

## Native Reuse Audit

| Requirement | Source path and native symbol | Reuse decision / reason | Verification |
| --- | --- | --- | --- |
| Access | StorefrontApi/Security/StorefrontScope.cs, StorefrontAuthorizationFilter.cs; existing Orders permission | Same owned order query, Bearer policy and permission; no admin authorization exposed | Wrong customer/store/deleted ID, no token |
| Customer eligibility | Core/Checkout/Orders/Extensions/OrderExtensions.cs: CanCancelOrder; Core order and shipping/payment enums | Reuse native predicate and add strictly narrower customer-only policy | OrderCancellationPolicyTests; runtime shipment/financial records |
| Historical evidence | StorefrontApi/Services/CheckoutPlacementEvidenceStore.cs: ReadAsync; OfflineCheckoutPolicy; Core payment service | Reuse persisted placement evidence and audited offline provider; do not infer payment history from status alone | Missing/mismatched evidence and provider |
| Cancellation effects | Core/Checkout/Orders/Services/OrderProcessingService.cs: CancelOrderAsync, SetOrderStatusAsync; Core/Catalog/Products/Services/ProductService.cs: AdjustInventoryAsync | Call existing service with customer notification; outer SQL Server serializable transaction holds order and eligibility reads through native saves. No copied inventory/order state logic | Real provider concurrent requests and injected failure, assert status/stock/notes |
| Shipping | Core/Checkout/Shipping/Scheduling/Services/DeliveryReservationService.cs: TryReleaseForOrderAsync; DeliveryReservationCleanupTask | Native CancelOrderAsync defers delivery release when an outer transaction exists. Reuse its idempotent native release after commit, scheduled reconciliation if it fails | Confirmed slot releases once; simulated release failure and repair |
| External payments/ERP | PaymentGateway/Services/OnlinePaymentPlacementResolver.cs, OnlinePaymentSettlementService.cs; ERP/Services/ErpNativeOrderGuard.cs; ERP/README.order-dispatch.md | Exclude online, paid and historical/ambiguous orders; payment start checks supported online method and matching evidence; ERP native order dispatch requires paid order. No external operation or reverse dependency. This does not independently query historical external journals | Payment/ERP test cases and manual reconciliation |
| Frontend | StorefrontApi/Models/OrderActionsDto.cs; Controllers/OrdersController.cs; Swagger | Existing CanCancel field; additive bodyless route and status DTO | SwaggerContractTests and policy tests |
| Release | Root AGENTS.md; dev-docs/framework/web-api/native-reuse-audit.md | Conservative release guard; no DB setting/table or change to native admin configuration | Disabled by default, verified SQL Server workflow before enable |

## Safety gate / verification required

The route remains disabled by default (StorefrontApi:EnableCustomerOrderCancellation). The separately approved lifecycle coordination phase adds a Core-owned SQL Server order application lock to the existing native mutation entry points and Storefront cancellation. Do not enable solely because the code is present. The relational and end-to-end verification below has not been executed. Native order-note hooks publish OrderUpdatedEvent during save completion; atomicity of subscribers or other external effects is not asserted. Native admin cancellation still uses its existing multi-save workflow; the lock prevents concurrent cooperating operations, not crash-induced partial writes in that workflow. Direct SQL, imports and arbitrary third-party writers that bypass these entry points do not acquire the lock.

## Shared lifecycle coordination (approved phase 3)

| Requirement | Native source | Decision and verification |
| --- | --- | --- |
| Cross-replica exclusion | Core/Checkout/Orders/Services/OrderProcessingService.cs, OrderProcessingService.Payment.cs; StorefrontApi/Services/OrderCancellationService.cs; StorefrontApi/Security/GuestCartSqlLock.cs | Core order-specific SQL application lock. Existing guest-cart lock is adapter-owned and cannot be referenced by Core. Native session lease does not introduce a SQL transaction around external capture; existing explicit transactions hold their transaction-owned lock until commit. Nested calls reuse session ownership where present. Other database providers retain existing behavior. |
| Stale operator | OrderProcessingService.CancelOrderAsync, CompleteOrderAsync, DeleteOrderAsync, MarkAsAuthorizedAsync, MarkOrderAsPaidAsync, CaptureAsync | Recheck persisted lifecycle fields against original tracked values after acquiring the lock; reject stale state instead of overwriting intentional settlement fields. Existing native eligibility and business effects preserved. |
| Shipping | OrderProcessingService.AddShipmentAsync, ShipAsync, DeliverAsync; native Shipment and ShipmentItem | Check order, item and shipment snapshots after locking; refuse shipment creation/dispatch/delivery on a cancelled order. Admin ShipmentController metadata edits and deletion join the lock as well. Native quantity/rate/status logic unchanged. |
| Inventory/total edits | OrderProcessingService.UpdateOrderDetailsAsync; Web/Areas/Admin/Controllers/OrderController.cs (EditOrderTotals, DeleteOrderItem, AddProductToOrder) | Hold the same lock through native inventory and direct row writes; no copied stock logic. Preserve current native permissions. |
| Customer scope | StorefrontApi/OrderCancellationService.CancelAsync | Check ownership before locking, recheck after lock inside existing serializable transaction; hold outer lease through commit and native delivery release. Existing policy and API contract unchanged. |
| Localization | Core/Migrations/SmartDbContextDataSeeder.cs | Native EN/FA locale resource for stale or busy operator; verify resource refresh on deployed databases. |
| Verification | CustomerNotificationSqlServerTests | Add isolated SQL Server tests for nested session ownership, stale native state, transaction ownership and blocking. No execution. Full native cancellation/inventory/event and concurrent admin workflows remain required. |

The lifecycle lock is scoped to one database/order and SQL Server. Existing payment settlement transactions can encounter a lock/row-lock ordering conflict; fail closed and preserve the existing reconciliation behavior, never replay a bank mutation. No automatic retries. No new schema or API shape. Review must verify native event consumers do not attempt a conflicting order lock in an independent synchronous scope, provider lock failure handling, all remaining native/extension writers (especially any OData, imports or direct SQL outside the reviewed entry points), and real SQL Server behavior before activation.

For isolated development verification only, set StorefrontApi__EnableCustomerOrderCancellation=true. Keep the production default disabled. The release guard is temporary and scoped to this capability; no change to online payment activation.

Required verification: Build; policy/Swagger tests; isolated SQL Server real native service transaction and failure rollback; two simultaneous cancellation requests; stale admin cancellation, payment marking and shipment creation races; check one inventory adjustment, native queued email, notes and post-commit delivery cleanup; verify related event subscribers and existing routes. No build, test, database operation, or live ERP/bank call was executed in this session. Targeted SQL Server lock test source was added; full native relational/concurrency verification and production activation remain outstanding.
