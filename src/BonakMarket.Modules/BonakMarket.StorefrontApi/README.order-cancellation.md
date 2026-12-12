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

The new route is deliberately disabled by default (StorefrontApi:EnableCustomerOrderCancellation). The existing native MVC/admin single and bulk cancellation, payment-marking and shipping writers do not participate in this module's transaction. Serializable protects concurrent Storefront mutations and makes native database writes within the same scoped context atomic; it cannot protect an admin writer that previously read stale state and later writes outside this transaction. Native order-note hooks publish OrderUpdatedEvent during save completion; atomicity of subscribers or other external effects is not asserted. Do not enable on production until these races and transaction behavior are resolved or deployment isolation is independently established and reviewed. Do not enable solely because policy unit tests pass.

For isolated development verification only, set StorefrontApi__EnableCustomerOrderCancellation=true. Keep the production default disabled. The release guard is temporary and scoped to this capability; no change to online payment activation.

Required verification: Build; policy/Swagger tests; isolated SQL Server real native service transaction and failure rollback; two simultaneous cancellation requests; stale admin cancellation, payment marking and shipment creation races; check one inventory adjustment, native queued email, notes and post-commit delivery cleanup; verify related event subscribers and existing routes. No build, test, database operation, or live ERP/bank call was executed in this session. SQL Server relational/concurrency test implementation and production activation remain outstanding.
