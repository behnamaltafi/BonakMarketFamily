# Delivery scheduling — implementation phase 1

Base: develop at 47c501f6369efbf10309dfe68567121580a9fc10. The feature is not exposed or enabled in phase 1.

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
- Pending payment is a protected state. The future reservation service must use conditional database updates in a transaction, and must not rely on a process-local lock.

## Remaining work

Calendar generation/validation, reservation state machine, native checkout and payment recovery, cancellation and expiry task, admin permissions/resources/UI, Storefront API, targeted relational tests. No database update or build has been executed through the connector. Review provider schema alignment before enabling the feature.
