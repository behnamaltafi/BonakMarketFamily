# Customer notifications — phase 3 design and native reuse audit

Status: design checkpoint only. No runtime, Core, schema, native UI or existing contract changes. The proposed initial scope is an in-app transactional notification center for registered customers. It is not SMS/email history, push delivery or marketing campaigns. The exact visual requirements were not independently revalidated against Figma for this phase.

## Ownership and approval

A customer notification is durable customer-owned business state, independent of the delivery channel. The proposed authoritative owner is Core/Platform/Messaging (entity, lifecycle and query/service); StorefrontApi is the transport adapter. Do not add a competing notification store to StorefrontApi, repurpose operational message rows or expose email/SMS bodies. Before implementing, obtain explicit approval for the Core entity/map, native FluentMigrator schema/registration, transactional notification production at appropriate native order/shipment boundaries, and privacy lifecycle integration. Assess the exact hooks and transaction coverage before modifying them; any additional module or infrastructure changes need separate approval.

## Native Reuse Audit

Inspected develop e3f8311f3baaff05ec930ecee86be0a29fb76141, root AGENTS.md, dev-docs/framework/web-api/native-reuse-audit.md and dev-docs/framework/platform/events.md; enumerated the native tree and related modules.

| Requirement | Existing source and symbol | Decision and gap | Verification |
| --- | --- | --- | --- |
| Customer-visible order communication | Core/Checkout/Orders/Domain/OrderNote.cs, OrderNote.DisplayToCustomer; Web/Areas/Admin/Controllers/OrderController.cs, OrderNoteInsert | Reuse visible notes as a possible source; never expose internal notes or blindly reinterpret them as all notifications. Notes lack a read lifecycle. | Hidden/deleted note and foreign order exclusion. |
| Order lifecycle | Core/Checkout/Orders/Services/OrderProcessingService.cs, SetOrderStatusAsync, CancelOrderAsync, ShipAsync, DeliverAsync; OrderProcessingService.Payment.cs, MarkOrderAsPaidAsync; Core/Checkout/Orders/Events/OrderEvents.cs | Reuse authoritative state transitions; do not copy order processing or infer payment from order status. OrderUpdatedEvent is not a unique lifecycle event; OrderNoteHook publishes it after save, which is not necessarily outer transaction commit. | Native and API paths, rollback, duplicate delivery, repeated status transitions, admin cancellation, one notification per committed event. |
| Email | Core/Platform/Messaging/Services/IMessageFactory.cs, CreateMessageAsync; Domain/QueuedEmail.cs; Events/MessageQueuingEvent.cs; Core/Checkout/Orders/Extensions/OrderMessageFactoryExtensions.cs | Preserve native email templates/queue. QueuedEmail has addresses and body but no customer/store-owned read state; queuing is not delivery or order commit. Do not make email activation a prerequisite for in-app events. | Email behavior unchanged; no email contents or attachment access through API. |
| SMS | MultiSms/Services/SmsHistoryStore.cs, CreateMessageMetadata, SearchAsync; Configuration/SmsGatewaySettings.cs | Preserve existing SMS transport and retention. History is administrative, phone-based and may contain protected OTP material. Never expose it. | OTP and provider metadata absent from DTOs. |
| Durable delivery | Messaging/README.md, Contracts/IOutboxPublisher.cs; Domain/OutboxMessage.cs, InboxMessage.cs, MessageHistory.cs; Services/MessageRetentionService.cs | Existing transport, not a customer inbox. Reuse typed local delivery where a committed producer and module dependencies permit; do not make Core reference an optional module. Payload retention/redaction and processing status differ from read state. A post-save event alone is not atomic. | Commit/rollback, retries, redelivery, retention and failure isolation. |
| Online payment and ERP | PaymentGateway/Services/PaymentAppliedOutbox.cs; ERP/Services/ErpNativeOrderGuard.cs | Native verified/applied payment evidence is authoritative. Reuse committed order payment facts and existing durable event where appropriate; no second payment or ERP workflow. | Pending/failed/ambiguous attempts do not create success notifications; no ERP dispatch side effects. |
| Ownership, authorization and API paging | StorefrontApi/Security/StorefrontScope.cs, Orders; StorefrontAuthorizationFilter; Permissions.cs; Models/PageRequest.cs; Queries/NativePaging.cs | Reuse JWT/customer/store security, permissions, standard paging and ProblemDetails. Add a dedicated notifications permission and provision it via the existing permission lifecycle (verify existing installations). | 401/403/404, isolation across customers and stores, bounded paging and stable ordering. |
| Privacy | Core/Platform/Identity/Events/CustomerAnonymizedEvent.cs, GdprCustomerDataExportedEvent.cs, GuestCustomerDeletingEvent.cs | Minimize retained data, reuse native anonymization/export/deletion lifecycle; review exact hooks before implementation. | No cross-customer access after anonymization or deletion; retention and export tests. |

## Proposed v1 contract (additive, not implemented)

- GET /api/storefront/v1/notifications?isRead=false&page=1&pageSize=20 — PageDto<CustomerNotificationDto>; optional read filter and standard bounded paging, descending CreatedOnUtc then Id.
- GET /api/storefront/v1/notifications/unread-count — NotificationUnreadCountDto.
- PUT /api/storefront/v1/notifications/{id}/read — bodyless idempotent mark-read; 204 or scoped 404.
- PUT /api/storefront/v1/notifications/read-all — bodyless mark currently visible unread notifications for this customer/store, 204. Define concurrent insert semantics explicitly before coding.

CustomerNotificationDto: id, type (stable code), title, message, createdOnUtc, readOnUtc (nullable), orderId (nullable when not order-related). Keep related resource identifiers typed and scoped. No domain entities, raw HTML, recipient phone/email, provider payload or arbitrary redirect URLs. Use native EN/FA localization; do not hardcode Persian in code. Store typed event facts and localize the display at read time where possible. Do not accept CustomerId or StoreId from clients. Reuse PageRequest/PageDto and the standard serialization and Swagger infrastructure.

## Proposed implementation steps after approval

1. Confirm existing native event/save/transaction boundaries and approved data retention policy. Design one native customer notification entity with customer/store scope, immutable event identity (database unique constraint), occurrence timestamp and nullable read timestamp; indexed owner/store/read/time access. Use native FluentMigrator only; do not execute migration.
2. Add native query/read lifecycle and atomic idempotent creation at approved native boundaries. Ensure rolled-back transactions cannot create visible notifications. If native operations span multiple commits, explicitly resolve the completion boundary instead of reporting uncommitted side effects as success. Do not reconstruct history from localized order-note strings.
3. Add Storefront controller, typed DTOs, permission, scoped queries and Swagger documentation/examples. Keep existing APIs unchanged.
4. Add targeted contract, policy and actual SQL Server integration tests for isolation, rollback, duplicate events, stable paging, read-all concurrency, and native workflows. Review each diff before committing. No build, tests or migrations were executed at this checkpoint.

Initial proposed transactional types: order placed, payment confirmed, order shipped, delivered, cancelled. Do not implement promotions, bulk manual campaigns, push/device tokens, preference management or historical backfill without a separate scope decision.
