# Customer notification policy — phase 1 design checkpoint

Status: design and native reuse review only. No runtime changes, migrations, activation or delivery. The following is a proposed scope, not an assertion that the notification system has been implemented or that native changes have been approved.

## Ownership and boundaries

Core/Platform/Messaging owns the shared customer notification policy, customer/store eligibility, event semantics and durable in-app notification records. Core/Catalog owns native stock subscriptions and availability; Core/Checkout owns shopping lists and order milestones. StorefrontApi is a transport adapter. Messaging owns the durable transport/worker and operational backend UI; MultiSms owns provider configuration, templates, routing and SMS history. Core must not reference those modules. Choose a narrow Core-owned integration contract only if the existing native extension points cannot safely stage durable delivery; trace commit boundaries first.

Use a fixed catalog of event kinds and three existing channels (in-app, SMS, email). Push and promotional campaigns are not part of this rollout. Security/OTP, ERP synchronization, payment settlement, accounting and native business events are not controlled by notification switches. Do not change existing API contracts, native email behavior, or enable new SMS delivery by default on upgrade.

## Proposed event policy

The table describes the desired post-configuration policy, not enabled deployment defaults. Preserve existing order in-app and native email behavior during the transition. All new SMS and product alert routes start off until explicitly configured and verified.

| Event | In-app | SMS | Eligibility / coalescing |
| --- | --- | --- | --- |
| Order placed | On | Recommended | One per order after placement. For already-paid checkout, include confirmed payment in the same SMS; do not wait for payment before acknowledging placement. |
| Payment confirmed | On (existing) | Off | Confirm actual persisted payment; never infer from order completion. |
| Order shipped | On | Recommended | Existing whole-order shipped milestone; no repeated SMS for intermediate logistics. Partial shipment behavior is unchanged. |
| Order delivered | On | Recommended | Existing whole-order delivered milestone. |
| Order completed | Off for new notification | Off | No second new notification for the same delivery; retain native email behavior. |
| Order cancelled | On | Recommended | One confirmed cancellation, not an attempted cancellation. |
| Refund succeeded | Future | Future | Only verified final refund; no inferred success. |
| Delivery appointment changed | Future | Future | Only a confirmed customer-impacting change; not every edit. |
| Support reply | Future | Off | One actionable reply, not status churn. |
| Explicit back in stock | Opt-in | Opt-in | One-shot request for an eligible product in a store; selectable supported channels. |
| Saved-list back in stock | Opt-in | Off | List opt-in and customer preference; suppress overlap with explicit subscription. |
| Saved-list price drop | Opt-in | Off | Customer/store/variant/quantity-aware native calculated price; meaningful drop. |
| Saved-list discount | Opt-in | Off | Effective newly applicable discount; combine with price-drop alert for the same observation. |

Intermediate fulfillment, repeated stock updates while available, cart abandonment, wishlist addition and routine catalog edits do not produce new customer notifications. Keep existing status history and native customer email templates intact. Do not create campaigns or push integrations in this scope.

## Policy precedence and controls

Apply master, store/event/channel switches before subscriber lookup or pricing. Apply the administrator's channel policy, customer preference and any product/list opt-in; a customer may narrow but not expand administrator authorization. Security messages remain independent. Validate customer/store ownership and active permissions, consent and verified destination before delivery. Use IStorefrontSmsProfileService for verified phone where available; no fallback to an arbitrary address phone. An unavailable channel cannot be silently replaced by another channel.

Keep per-customer/store preference defaults backward compatible; product/list alerts require explicit opt-in and SMS consent. Allow cancellation independently of whether a product is currently out of stock. Explicit stock requests are consumed only after all selected eligible channels have a durable, recoverable disposition, not merely after an email attempt. Preserve the old email subscriptions and their semantics; design migration of channel preferences before changing this service. Do not automatically enroll existing lists or customers.

Use ISettings and ISettingFactory with explicit store IDs, native cache invalidation and validation. Avoid a parallel settings table. The backend should offer a compact event/channel matrix, global emergency stop, store scope, customer opt-out policy, links to existing SMS/email template configuration and channel readiness. Use a dedicated read/manage permission and antiforgery on writes. Do not copy SMS secrets, templates or history into a second admin subsystem. Mark unavailable event implementations as unavailable rather than displaying working toggles.

Suggested initial controls (subject to load testing): catalog processing every 15 minutes using native task scheduling, batch 200, bounded concurrency, minimum drop 5 percent, repeat cooldown 24 hours, optional SMS quota initially 1000/day, in-app read/unread retention 30/90 days. Separate transactional delivery capacity from optional quotas; optional backlog must not starve transactional work. Do not duplicate the scheduler interval, worker lease or cleanup options when an existing setting already controls the same operation. Validate limits and use UTC; no full-catalog or all-customer scan.

## Native reuse audit

Paths below are relative to src/ unless otherwise specified. Inspected develop and the open PR #65 preference branch. Further tracing is required before runtime implementation, especially native call sites and transaction ownership.

| Requirement | Native source / symbol | Decision and gap | Planned verification |
| --- | --- | --- | --- |
| Order milestones | BonakMarket.Core/Platform/Messaging/Hooks/OrderNotificationHook.cs; Services/OrderNotificationMilestones.cs | Extend policy at existing milestone source; it stages records before save completion. Do not subscribe to a second independent milestone source. | OrderNotificationMilestonesTests; rollback, retry, immediate paid placement and split fulfillment. |
| In-app ownership | BonakMarket.Core/Platform/Messaging/Domain/CustomerNotification.cs; CustomerNotificationMap.cs; Services/CustomerNotificationQueries.cs; CustomerNotificationService.cs | Extend existing model only after approval. Required order FK, unique order/kind and live order ownership filter prevent product subjects today. Preserve order guarantees. | CustomerNotificationSqlServerTests; cross-customer/store, deleted records, unique indexes and existing unread/read behavior. |
| API | BonakMarket.Modules/BonakMarket.StorefrontApi/Services/CustomerNotificationFacade.cs; NotificationKindMapping.cs; Models/CustomerNotificationDto.cs | Extend only additively with approved typed product subject fields; preserve existing routes, type codes, nullable OrderId and paging. | CustomerNotificationContractTests, Swagger, old client deserialization. |
| Explicit stock subscription | BonakMarket.Core/Catalog/Products/Domain/BackInStockSubscription.cs; Services/StockSubscriptionService.cs; BonakMarket.Web/Controllers/ProductController.cs | Reuse product/store/customer subscription and native eligibility/quota. Current service sends email and deletes processed subscriptions, even when no valid email. Extend carefully; no separate product subscription table. Variant-level subscription is not established by current model. | Subscribe/unsubscribe, unavailable/available transitions, valid email legacy behavior, cancellation after stock return, channel failures and races. |
| List preferences | Open PR #65: ShoppingListNotificationPreferences.cs; ShoppingListService.cs; SavedListsController.cs | Reuse default-false list flags and owned APIs. Keep PR untouched; later list implementation depends on this PR or equivalent reviewed integration. | SavedListContractTests, ShoppingListSqlServerTests, no implicit subscriptions. |
| Price and availability | BonakMarket.Core/Catalog/Pricing/Services/IPriceCalculationService.cs; PriceCalculationService.cs; BonakMarket.Core/Catalog/Configuration/CatalogSettings.cs; existing saved-list catalog projection | Use native pricing, availability, ACL and store/customer context; never use Product.Price alone. Inspect actual ERP write paths and variant support before selecting observation source. | Customer-specific pricing, variant, quantity, currency, ACL, bulk import and no-change cases. |
| SMS | BonakMarket.Core/Platform/Messaging/Services/ISmsSender.cs; BonakMarket.Core/Platform/Identity/Services/IStorefrontSmsProfileService.cs; BonakMarket.Modules/BonakMarket.MultiSms/Services/SmsGatewaySender.cs; SmsTemplateCatalog.cs | Reuse template sender, verified phone, safe failover and history. Provider acceptance is not handset delivery. SMS timeout with uncertain outcome must not trigger blind retry or fallback. | Verified destination, template mapping, readiness, ambiguous result, no OTP change. |
| Native email | BonakMarket.Core/Checkout/Orders/Extensions/OrderMessageFactoryExtensions.cs; Checkout/Shipping/Extensions/ShipmentMessageFactoryExtensions.cs; Catalog/Products/Extensions/CatalogMessageFactoryExtensions.cs | Reuse IMessageFactory and native template/queued email flow. Existing email behavior is separate until its call sites are audited and migration approved. | Existing templates, store/language, no duplicate email. |
| Durable transport | BonakMarket.Modules/BonakMarket.Messaging/Contracts/IOutboxPublisher.cs; Services/OutboxDispatcher.cs; Configuration/MessagingSettings.cs; Tasks/MessagingWorker.cs; Tasks/MessagingCleanupTask.cs | Reuse queue, leases and retry infrastructure. Publisher stages in caller's context and does not commit. No fire-and-forget notification; avoid Core-to-module dependency. | Atomic staging, rollback, competing workers, recovery after crash, bounded cleanup and queue isolation. |
| Settings/backend | BonakMarket.Core/Platform/Configuration/Services/ISettingFactory.cs; BonakMarket.Modules/BonakMarket.Messaging/AdminMenu.cs; Controllers/MessagingAdminController.cs; Security/MessagingPermissions.cs; BonakMarket.Modules/BonakMarket.MultiSms/AdminMenu.cs | Reuse native settings/cache and existing backend, add a policy editor with permissions after owner approval. | Store override, save/reload without restart, stale cache, unauthorized edit, CSRF and localized labels. |

References: dev-docs/framework/web-api/native-reuse-audit.md; dev-docs/framework/platform/configuration.md; dev-docs/framework/platform/events.md; dev-docs/framework/platform/scheduling.md.

## Delivery and consistency requirements

- Check policy at generation and immediately before dispatch; pending jobs disabled by policy or customer opt-out must be suppressed without blocking business events. Re-enabling a route does not replay suppressed or historical changes.
- Use stable logical keys per recipient/store/subject/event occurrence/channel. Keep existing per-order milestone uniqueness. A product may appear in several lists; explicit subscription and list observations must not cause duplicate delivery for the same eligible occurrence. Preserve valid future stock cycles and genuine new requests.
- Keep notification creation/queue staging atomic where needed; external SMS calls happen only after commit. Transport failures must not roll back orders. Distinguish provider acceptance, failure and ambiguous outcome; never claim delivery based on acceptance.
- Native scheduled context defaults to a system customer and primary store; never use that context to calculate all recipients' prices or access. Use explicit customer/store context. No unbounded fan-out, use indexed candidate lookup and bounded batches, and revalidate access at dispatch.
- Catalog notification expiry, coalescing, baseline on activation and subscription lifecycle must avoid stale alerts or replay storms. Do not retain personal data beyond necessary history. Cleanup must not remove an active queue claim or deduplication protection before retry/replay windows expire.
- All customer/backend errors and labels use English/Persian localization resources. No sensitive phone, OTP, credentials or provider response details in customer-facing errors. Keep stable machine-readable API codes.

## Explicit approval gate and implementation sequence

1. This checkpoint: documentation only. No feature is activated.
2. Request specific approval to add Core/Platform/Messaging policy settings and evaluator, and modify OrderNotificationHook to gate existing in-app milestones; preserve default behavior, no schema change or public API change. Extend the existing backend Messaging configuration with a permission-protected event/channel editor and readiness indicators. No SMS dispatch yet.
3. Separately approve Core customer/store preference persistence and additive StorefrontApi settings routes. Inspect native identity attributes before choosing persistence.
4. Separately approve the durable order notification bridge and template configuration. Confirm commit boundaries and avoid changing existing order/payment logic.
5. Separately approve changes to BackInStockSubscription, StockSubscriptionService and native product subscription call sites, plus subject-aware CustomerNotification schema, queries, FluentMigrator upgrade and additive product APIs. Preserve old subscription delivery and existing order records.
6. Implement list observation after PR #65 integration, with native pricing and ERP change audit. Apply bounded processing, deduplication and cleanup from the first producer. Add monitoring from existing queue/history, then verify rollout.

Alternatives rejected: direct SMS calls inside the order save, parallel notification tables/modules to avoid Core ownership, per-product polling of every customer, and automatic opt-in. Main risks: order transaction failures, cross-store/role disclosure, duplicate SMS on replay, legacy subscription loss, breaking existing order notification queries, and high ERP fan-out. Each runtime phase requires a separate complete pre-commit diff review, contract checks and an approved scope. Add targeted test source; execute build/tests and migration only as directed by the user. No merge before verification.

## Checkpoint review

This change is a single new implementation note, not runtime implementation. It records the inspected source, boundaries, compatibility risks and planned verification. It does not modify Core, Web, schema, API, existing PRs or CI/CD. No build, tests or database migrations executed.

## Phase 2 — administrator policy (bounded implementation)

Approved scope: Core policy settings/evaluator, existing order hook, Messaging backend editor, no schema/API change or SMS dispatch. The settings are persisted through native Setting entries; global and per-store event flags default true to preserve existing generation. Global flags are a hard ceiling: an override can narrow but not re-enable a globally disabled event. The native StoreScope component, LoadSetting/SaveSetting filters and setting-editor override switches preserve per-property inheritance. The existing messaging.configure permission and antiforgery protect the editor. A stale posted scope is rejected.

The hook checks relevant changes and the global/store policy before persisted milestone queries and filters detected milestones before customer/deduplication queries. Existing order history, ownership, uniqueness, email, OTP and business workflows are not changed. Policy reads use ISettingFactory's cache and existing SettingService invalidation; no external calls or extra SaveChanges in the hook. Settings are applied to subsequent saves after cache invalidation, not to an already executing hook. There is no replay/backfill.

The editor shows SMS as not connected and email as native-managed; product routes remain unavailable. Do not use the OTP-specific availability service as a general notification SMS readiness check. New channel delivery, customer preferences, product alerts, retention and limits are later phases. The policy is not a switch for native email or all queue processing.

Review targets: CustomerNotificationPolicyTests, CustomerNotificationSqlServerTests, existing milestone/contract tests, native settings save/inheritance, cross-store/global switch, permission and antiforgery, localized UI and cache invalidation on the deployed topology. No build/test/migration executed. Native settings query failures retain the existing hook's failure semantics; test order saves under settings/cache failure and concurrent settings changes before release.

## Phase 3 — customer preferences: implementation scope awaiting native approval

This is a source-backed design checkpoint, not runtime support. The previous administrator policy remains authoritative. Only order in-app delivery is connected in phase 2; do not introduce working-looking switches for unconnected SMS, email, stock, saved-list or promotional producers.

### Contract and precedence

- Add a private GET /api/storefront/v1/notifications/preferences and a PUT /api/storefront/v1/notifications/preferences/{category}/{channel}. GET returns a bounded typed collection of supported rules; PUT replaces a single explicit boolean preference and returns the updated rule. Use stable category/channel codes (initially order_status/in_app), require a non-null JSON boolean enabled, and reject unknown or unsupported combinations. Existing notification list/read routes and DTOs remain unchanged. Future rules can be added without requiring existing clients to PUT newly introduced fields.
- Distinguish the stored customer preference (enabled) from administrator allowance (allowedByStorePolicy). For the order category the latter means at least one current milestone is allowed by global and store policy; it does not guarantee delivery of every event. A customer can opt out even when the administrator has disabled a rule. Do not erase a preference when administrator policy changes.
- Existing customers with no preference retain order in-app notifications by default. Disabling a preference only suppresses new records, not history or native order/payment processing. Re-enabling does not backfill. OTP and native email behavior remain independent.
- Later transactional SMS may default to allowed by the customer only after approved activation of that channel, with verified destination and independent opt-out. For explicit stock alerts, the product subscription and its selected channels are the positive opt-in; an account-level preference can suppress them but must not automatically enroll customers. Saved-list flags in PR #65 remain the per-list opt-in. No automatic marketing consent. No new channel or alert producers in phase 3.

### Persistence and authorization

The native GenericAttribute model has EntityId, KeyGroup, Key, StoreId and Value. The existing index on EntityId/KeyGroup is not unique per store/key. GenericAttributeService caches collections per request; GenericAttributeCollection.Get/Set accepts an explicit store ID, but the first matching key wins and TrySet alone does not guarantee concurrent first-write uniqueness. Do not rely on implicit current store or cached collection in worker code.

Use one fixed native Customer generic-attribute key per supported category/channel, exact positive StoreId, and a version-independent boolean value. No new table, EF migration or modification to the shared generic attribute service. Core/Platform/Messaging owns reading/writing and policy defaults, using native attribute storage/collection in an isolated SmartDbContext from IDbContextFactory. A serializable write transaction reads the exact scoped key, then inserts or updates only the relevant attribute; reuse the native collection for persistence if its scoped-query behavior is verified. Do not commit unrelated tracked changes. Treat pre-existing duplicate or malformed values as a diagnosable conflict for writes and suppress optional delivery safely until repaired; no arbitrary first-row resolution. Verify concurrent first writes on SQL Server and supported providers; do not assert database uniqueness without a constraint. No schema changes are approved for this phase. If native persistence cannot be made safe in this boundary, stop for renewed approval rather than adding a parallel table.

Read the current preference uncached using the explicit order customer/store in OrderNotificationHook after detecting eligible kinds and validating the live registered customer, before existing deduplication/insert. Avoid a query if global/store policy or milestone detection has already suppressed the event. Reuse CustomerNotificationQueries eligibility. A preference save and an in-flight order notification can race; subsequent generation after a committed opt-out must respect the new value. The later dispatch phase must recheck opt-out before external delivery.

Core service validates live registered, active, non-system customer and existing positive store. Storefront adapter uses StorefrontRequestContext from the existing verified Bearer filter; no caller-supplied customer ID or store ID. Use Notifications permission and existing Orders access for the initial order-only settings, consistent with NotificationsController. When independent product rules are introduced, revisit category-specific permissions without weakening the existing order endpoints. Preserve localized ProblemDetails, stable error codes, validation semantics and Swagger examples. Add EN/FA resources in the owning module, not hardcoded Persian in code.

### Native reuse audit for phase 3

| Requirement | Native source (under src/) | Decision / gap | Planned verification |
| --- | --- | --- | --- |
| Customer preference storage | BonakMarket.Core/Common/Domain/GenericAttribute.cs; GenericAttributeCollection.cs; Services/GenericAttributeService.cs; Identity/Domain/Customer.cs | Reuse Customer attributes with exact store scope, isolated writes and a fixed key. No custom settings table. Native cache and nonunique storage require explicit concurrent-write handling. | Missing default, two stores, two customers, replay, concurrent first write, malformed/duplicate row. |
| Scope and persistence | BonakMarket.Core/Checkout/ShoppingLists/Services/ShoppingListService.cs; Messaging/Services/CustomerNotificationQueries.cs | Reuse isolated factory/serializable pattern and registered-customer eligibility; do not reuse wishlist permission for order settings. | Live eligibility, rollback, concurrent request conflict and no unrelated saves. |
| Generation | BonakMarket.Core/Platform/Messaging/Hooks/OrderNotificationHook.cs; Services/CustomerNotificationPolicy.cs | Extend existing policy, never add another order event source. | Opt-out suppresses future records; prior records remain; re-enable has no backfill; admin remains a hard ceiling. |
| Mobile contract | BonakMarket.Modules/BonakMarket.StorefrontApi/Controllers/NotificationsController.cs; Security/StorefrontAuthorizationFilter.cs; Security/StorefrontRequestContext.cs; Services/CustomerNotificationFacade.cs; Swagger/StorefrontOperationDocumentation.cs | Add typed endpoints/DTOs and reuse existing scope, permissions, localization and JSON error infrastructure. | Route/auth reflection, GET read-only, explicit bool validation, unknown rule, no owner/store input, additive schema and Swagger examples. |
| DI | BonakMarket.Core/Platform/Messaging/Bootstrapping/MessagingStarter.cs; BonakMarket.Modules/BonakMarket.StorefrontApi/Startup.cs | Core preference service scoped registration; Storefront thin adapter only. | Registration test and application resolution smoke. |

### Requested native scope

Add preference model/service in Core/Platform/Messaging and its registration in MessagingStarter; extend OrderNotificationHook and the existing policy/queries only where necessary. Add the Storefront preference endpoints, typed models, adapter, resource/Swagger and targeted test source. Do not modify GenericAttribute or Customer schema, payment/shipping/ERP/OTP logic, existing HTTP contracts or other native modules. Alternatives rejected: a second preference table to avoid native reuse, putting domain storage solely in StorefrontApi, anonymous or client-supplied ownership, and an implicit marketing opt-in. Verify actual SQL Server behavior, store isolation, hook staging and permission/serialization before merge; build and test execution remains with the developer.

Remaining blockers: explicit approval for this native scope and execution of phase 2/3 verification. PR #65 is still open and is not a prerequisite for phase 3 order preferences; list alerts will depend on its later integration.

## Phase 3 — implementation

The approved order in-app preference is now implemented as a native Customer GenericAttribute with key Notifications.OrderStatus.InApp and explicit positive StoreId. Default is enabled; only a changed value is persisted. The preference service uses an isolated factory context, a serializable write transaction and live customer/store eligibility. The storage query deliberately bypasses the native request collection cache and detects duplicates instead of choosing the first row. No new table, migration, native attribute service modification or unrelated save. Existing privileged generic-attribute admin/OData operations remain unchanged; uniqueness outside this service is not guaranteed. Invalid or duplicate values suppress new order notifications and return a scoped conflict to the preference API.

The existing order hook reads the preference only after policy and milestone eligibility, before deduplication. History, existing DTOs, existing order status changes and email/OTP remain unchanged. A committed opt-out applies to subsequent reads; an already in-flight hook can still race. No backfill. Customer preferences are retained when the admin ceiling is disabled.

GET /api/storefront/v1/notifications/preferences returns {"items":[{"category":"order_status","channel":"in_app","enabled":true,"allowedByStorePolicy":true}]}.
PUT /api/storefront/v1/notifications/preferences/order_status/in_app accepts {"enabled":false} and returns the single updated rule. Only the connected rule is exposed; no SMS, email or product producer is activated. The DTO and routes are additive and use existing verified Bearer/customer/store scope, Notifications and Orders permissions, localized business errors and Swagger examples.

Review: add CustomerNotificationPreferenceTests and extend CustomerNotificationSqlServerTests. Verify actual serializable concurrent first writes, deadlock/error recovery (reload after ambiguous outcome), settings/cache failure behavior, malformed/duplicate data, real permission enforcement, localized validation response and provider translation before merge. No build, test, migration or live delivery was executed. Future SMS/product channels need separate approval; existing stock-subscriptions API must be reused rather than duplicated.


## Phase 4A — external SMS fence (approved draft checkpoint)

The existing OutboxStatus.RequiresReview is reused as a committed no-retry fence, before any future external SMS call. Only a valid, live, owned order-sms claim can enter it. The same transaction records sms_requires_review in the existing attempt journal. Neither automatic retries/recovery nor the existing manual retry operation can reclaim this state, even after lease expiry. Provider acceptance can finalize only the exact fenced owner and updates its journal atomically; it is not handset delivery. Suppression before fencing cancels the row and retains its identity. The trade-off is an uncertain outcome (including a crash before the actual provider call) requires operator reconciliation rather than a blind resend. No new table, provider call, transport registration, policy activation or API change in this checkpoint. Added opt-in SQL Server test source for expiry, retry exclusion, foreign owner and acceptance. Build/tests/migrations not executed. Review: isolated short SQL transactions, guarded status/owner/destination, same-transaction journal, existing queue behavior unchanged. Further integration and readiness checks remain required.
