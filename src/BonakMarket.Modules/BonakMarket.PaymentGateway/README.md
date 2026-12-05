# Payment Gateway

## Current implementation status (phases 17–18)

Three provider identities, encrypted native settings, provisional wire clients,
shared durable initiation/confirmation, internal provider dispatch, read-only
history and reconciliation, and a shared native settlement transaction exist.
Actual online payments remain hard-blocked. No PSP observation is treated as
verified money until its merchant-specific contract is proven. The public
payment start API, native checkout integration and provider-specific callback
routes are wired behind the mandatory source-level release gate. All remain
unavailable for bank operations until phases 16 and 19 pass.

- [Phase 13: Zarinpal and unified reconciliation](README.phase13.md)
- [Phase 14: Shared durable payment lifecycle](README.phase14.md)
- [Phase 15: Shared native settlement and remaining activation gates](README.phase15.md)
- [Phase 17: Guarded native checkout placement](README.phase17.md)
- [Phase 18: Payment start, browser handoff and callback](README.phase18.md)

### Local validation

From the repository root, with the .NET 10 SDK:

```bash
dotnet build BonakMarket.sln -c Release
dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj -c Release --filter "FullyQualifiedName~Checkout.Payment"
```

Set `BONAK_PAYMENT_TEST_SQLSERVER` only to an isolated local SQL Server
connection string to run the fresh/migrated integration fixtures. They create
and drop uniquely named test databases and use fake PSP responses, never real
merchant credentials. Without it, the SQL fixtures are skipped. Existing
installations must run the module's forward-only migrations and refresh module
localization. The build, SQL and live PSP tests remain unexecuted here.

## Historical phase 1 foundation

Status: implementation in progress; not production-ready. No payment provider, callback,
HTTP client, payment start endpoint, or settlement service is registered. Do not deploy
this phase independently. Native orders and existing offline checkout are unchanged.

## Native Reuse Audit (develop be776eee852c0d6b41c20c1c81b7ac2c99917421)

Read root AGENTS.md, dev-docs/framework/commerce/creating-a-payment-provider.md,
framework/platform/database-migrations.md, framework/web-api/native-reuse-audit.md,
offline-checkout-confirmation.md and order-details-and-payment-status.md, and
compose/modules/examples/creating-a-domain-entity.md.

| Requirement | Native source (under src/) | Decision and gap | Verification |
|---|---|---|---|
| Payment provider | BonakMarket.Core/Checkout/Payment/Service/PaymentMethodBase.cs, PaymentService.cs; BonakMarket.Modules/BonakMarket.OfflinePayment/Providers/OfflinePaymentProviderBase.cs | Reuse PaymentMethodBase, Redirection type, Pending during native placement; create bank intent only after committed order. No native PayPal module on develop. | Future native provider integration; no network during PlaceOrder. |
| Provider settings, activation, ordering, ACL, store mapping | BonakMarket.Web/Areas/Admin/Controllers/PaymentController.cs; Areas/Admin/Views/Payment; Core/Checkout/Payment/Configuration/PaymentSettings.cs | Reuse native admin and provider metadata; no parallel settings or payment method table. Keep new provider disabled until credential and environment checks pass. | Native permission/activation/store tests. |
| Order ownership and checkout confirmation | StorefrontApi/Security/StorefrontScope.cs; Controllers/CheckoutSessionsController.cs; Services/OfflineCheckoutEligibility.cs, OfflineCheckoutPolicy.cs, CheckoutAttempt.cs; Core/Checkout/Orders/Services/OrderProcessingService.PlaceOrder.cs | Reuse customer/store scope, existing serializable confirmation reservation, OrderGuid unique index and exact expected total guard. Existing confirmation explicitly allows only audited offline providers and is disabled by default; no widening in this phase. | OfflineCheckoutContractTests, OrderPlacementSafetyTests; future checkout online allowlist and real SQL Server concurrent placement tests. |
| Amount and currency | Core/Checkout/Orders/Domain/Order.cs; OrderProcessingService.PlaceOrder.cs; StorefrontApi/Controllers/OrdersController.cs | Native OrderTotal is primary-currency decimal; CustomerCurrencyCode is NOT the denomination of stored totals. Snapshot trusted IRR denomination at order placement, validate unchanged total and immutable merchant config before sending. No assumption about historical order currency. Explicit integer rial/toman conversion; reject fractional conversion or overflow. | PaymentAttemptTests; historical currency change and exact quote tests. |
| Attempt persistence | Order.cs has AuthorizationTransactionId/Code and CaptureTransactionId but no attempt history; StorefrontApi/Services/CheckoutAttempt.cs is for checkout placement, not payment attempts | New PaymentAttempt only for provider intent, verification and application; no duplicate Order/Customer/settings. EF configuration for fresh installations, FluentMigrator for existing SQL Server installations. | Relational fresh/migrated parity and unique reservation tests required before runtime use. |
| Bank success vs order settlement | Core/Checkout/Orders/Services/OrderProcessingService.Payment.cs MarkOrderAsPaidAsync; Core/Checkout/Orders/Events/OrderEvents.cs | Reuse native order service, never set Paid directly. It saves via CheckOrderStatusAsync and publishes OrderPaidEvent; it is NOT automatically atomic with arbitrary module writes. Inspect side effects and prove settlement transaction boundary before implementation. | Fault injection, duplicate callbacks, cancellation and native admin races. |
| Durable downstream messaging | Messaging/Contracts/IOutboxPublisher.cs; Messaging/Services/OutboxPublisher.cs; ERP/README.customer-purchase.md | Existing outbox stages into scoped SmartDbContext; no new outbox. Enqueue deterministic event once, do not duplicate native OrderPaidEvent. ERP preparation is independent, not proof of purchase eligibility. Integration deferred until transaction/event ordering is verified. | Commit/rollback and idempotent downstream consumption tests. |
| Customer-facing security | StorefrontApi/Controllers/OrdersController.cs reads native status; WebApi/Controllers/Checkout/OrdersController.cs has Permission(Order.Update) for native mutations; Web/Controllers/OrderController.cs RePostPayment | Reuse existing status endpoint and explicit scope. Never expose OData writes, provider secrets, raw callback, or merchant reference. Audit real OData authorization and native repost/admin concurrent writers before online enablement. | JWT cross-customer/store, OData anonymous/customer denial, redirect allowlist and callback replay tests. |

## Phase 1 contract

- One attempt per order + idempotency key. A repeat with a different provider or
  merchant configuration is a conflict, not a new bank request.
- Persist Created then Initiating before any HTTP request. Unknown holds the same
  order reservation, including if authority was never returned. Local expiry,
  browser cancel, transport failure and timeouts cannot release the reservation.
- A single active reservation covers verified-but-not-applied payments as well.
  Release only after an authoritative definitive negative provider result.
  Successful on-bank payments after definitive failure remain recorded as
  RequiresReview, even when another attempt holds the reservation.
- Authority and reference uniqueness is scoped to provider and **stable merchant
  account identity**, not a credential rotation. MerchantConfigurationId is an
  immutable version handle; a real versioned secure settings strategy is required
  before live provider work. Do not store credentials on PaymentAttempt.
- Reconcile with authenticated provider evidence, not callback fields. If the
  provider verifies a supplied amount without echoing it, prove the provider's
  binding contract in the adapter; never fabricate verification evidence.
- Keep the order reservation after a primary bank success and application. The
  separate applied uniqueness constraint permits recording additional actual
  bank payments without accepting two settlements. Review-only attempts cannot
  be automatically applied.
- Revision is an optimistic concurrency token, not a distributed lock. Relational
  unique indexes and a durable conditional update/transaction are mandatory
  before any bank write. Never replay ambiguous outbound requests.

## Deployment and next gates

This is a non-operational foundation. Mapping and migration target SQL Server
using the repository's existing filtered-index conventions. Other database
providers are not verified; do not activate on them. Migration Down deliberately
preserves financial history. Existing and fresh schemas, SQL Server constraints,
module discovery, C# compilation, and tests are unverified in this editing
environment. The next phase must add secure provider configuration and a
disabled-by-default native provider, then validate actual gateway documentation
and real sandbox behavior before exposing checkout. No automatic failover,
refund, or ERP write in phase 1. No Core, Web, OData, CI, or existing module edits.

## First live provider: Pardakht Novin Arian (Eghtesad Novin)

The merchant already has an Eghtesad Novin gateway. Implement this provider
before Zarinpal or any other gateway, under the proposed system name
Payments.PardakhtNovin, using the native PaymentMethodBase and native settings.
Keep the provider unavailable until its exact contracted protocol is confirmed.

Public integration examples refer to both SOAP merchantService and REST IPG
interfaces. They are discovery leads, not an authoritative contract for this
merchant. Obtain the current PSP integration guide and/or WSDL/OpenAPI for the
assigned terminal. Confirm token request, browser handoff (GET or form POST),
callback fields, authenticated confirmation, status inquiry, reversal, final
success codes, repeated confirmation semantics, invoice identifier constraints,
amount denomination and time limits. Do not mix protocols or infer success from
callback data. Confirm whether a separate settlement operation is required.

Only sanitized documentation and sample payloads are needed for development.
Never commit terminal credentials, passwords, keys, card data or live payment
tokens. Configure actual credentials through the project's secure settings
mechanism when available. Resolve callback and gateway origins on the server,
use TLS, disallow unexpected redirects, and never retry ambiguous bank writes.
No live bank request or test payment is authorized by this phase.

The existing PaymentAttempt model remains the durable intent/verification
record; adjust its provider-specific identifier mapping only if the confirmed
contract requires it. Reuse existing native order status and messaging.

## Phase 2 — provisional PNA REST adapter

The user's chosen protocol is REST. The adapter implements the publicly shown
wire contract, not an official merchant-specific integration guide:

- https://github.com/shetabit/multipay/blob/master/src/Drivers/Pna/Pna.php
  (NormalSale / confirm, CorporationPin, integer IRR, numeric string OrderId,
  token, RRN, status 0 and repeat-confirm status 2).
- https://wordpress.org/plugins/pars-kit/ (independent implementation listing);
  the directory mirror lists the PNA inquiry and reversal endpoints, but their
  request/response semantics were not confirmed. No speculative invocation.

Native reuse: PaymentMethodBase and Redirection metadata, native
IPaymentMethodFilter discovery in PaymentService.GetAllPaymentMethodFilters,
ISettings + ISettingFactory store scope, ASP.NET Data Protection as already
used by ERP/Services/ErpSecrets and MultiSms/Configuration/SmsGatewaySettings.
Existing PaymentAttempt is used for the wire amount, token and intent status.
No parallel payment service, no new entity or migration, no Core/Storefront
changes. The provider has a hard runtime block in pre/process/post and is
excluded from checkout even if native activation is attempted.

NormalSale sends the persisted positive whole-rial amount, stable attempt ID
as the provisional numeric order ID, trusted callback URL and description.
Confirm sends only the stored authority, not a callback token. The result
exposes a provisional observation of bank status, matching token and nonzero
RRN; it never invokes RecordVerifiedPayment or MarkOrderAsPaidAsync. If an
amount is reported it must match, but its meaning is not verified. A missing
amount is not filled from the local order. Non-success HTTP, timeout, malformed
JSON, conflicting fields or a provider error cannot be interpreted as definitive
failure; the durable caller must retain the existing order reservation.

Credential resolver refuses mismatched store/account/config version; only the
native settings ciphertext is read. No admin credential write, historical
secret rotation store, callback controller, durable coordinator, reconciliation
job or public API is wired. The typed client is internal, with fixed PNA TLS
URLs, no cookie, redirects, HTTP loggers or retry policy. No real bank call is
made by this phase. The fake HTTP tests cover exact JSON, token URL safety,
unknown responses, mismatched verification, and the native hard block.

Production gates: confirm official PNA REST guide for the assigned terminal
(including allowed token alphabet, invoice ID constraints, callback URL,
authentication, definitive amount binding, repeated confirmation, inquiry,
reverse and settlement semantics), complete durable coordinator with DB
reservation and stable configuration history, admin settings, scope and
callback validation, native order settlement + outbox transaction, real SQL
Server/fake HTTP/approved sandbox tests. Build and tests are not executed in
this editing environment. The hard block must remain until all gates pass.

## Phase 3 — native merchant configuration

The PNA provider implements IConfigurable and links to the existing native
payment provider configuration layout. Use Admin > Configuration > Payment
methods > Pardakht Novin Arian > Configure (route /Admin/PardakhtNovin/Configure).
The admin view is localized in English, Persian and German per AGENTS.md.
AdminController supplies native authentication, admin IP validation and
antiforgery. Actions require the native PaymentMethod.Read or Update permission;
POST also explicitly requires antiforgery and HTTPS. Store scope comes from the
native admin store selector; all-stores scope cannot save credentials, and
single-store installations use their sole store's actual ID.

Native reuse audit: inspected OfflinePayment/Controllers/OfflinePaymentController,
its GenericConfigure view, Web/Areas/Admin/Views/Shared/Layouts/_ConfigureProvider,
StoreScopeViewComponent, Core/Platform/Configuration/Services/SettingFactory,
SettingService, SettingQueryExtensions, PermissionAttribute and AdminController.
Use native ISettings, SettingFactory.SaveSettingsAsync and native settings hooks;
do not add a credential table, global plaintext setting or custom settings engine.
Unlike ordinary settings, credentials cannot inherit global values. Exact
uncached store-specific rows are checked for consistency, and the data protection
purpose binds the ciphertext to store, account and configuration version.
The input is write-only, never returned to the browser. The form only accepts
POST data; failed model state is scrubbed. Persist and share the Data Protection
key ring securely across all app nodes; never log request bodies containing PINs.
Native activity logging may record encrypted setting values, never plaintext PINs.

To preserve reconciliation evidence, credentials may be corrected only before
any payment attempt exists. A serializable SQL Server transaction checks the
expected version, payment history and other store configurations before saving.
Future intent creation must participate in the corresponding transaction and
version checks. A single PNA merchant/store per installation is deliberately
supported in this phase until multi-store terminal identity and historical
credential rotation are designed. No credential deletion on module uninstall.
No live bank connection/test button and no enable switch bypass the hard block.
The settings readiness indicator proves local decryption only, not PSP acceptance.
The UI is not connected to checkout, and no new schema or Core/Storefront
changes were introduced.

Verification gates: credential protection unit tests (synthetic only), admin
ACL/HTTPS/CSRF/no-cache and write-only rendering, fresh/migrated SQL Server
installation, stale and concurrent saves, duplicate settings, store scoping,
history freeze and reinstall behavior. Build, tests and actual admin rendering
are not executed in this environment. Native payment integration and durable
callback/settlement remain deferred; no real payment is submitted.

## Phase 4 — durable initiation coordinator

Internal PardakhtNovinPaymentCoordinator orchestrates one bank NormalSale
request per persisted PaymentAttempt. It is not registered in Startup and
has no MVC/API caller. The native provider hard block remains unchanged.

Native reuse: read Core/Checkout/Orders/Domain/Order, OrderExtensions,
OrderQueryExtensions, OrderProcessingService.PlaceOrder, IPaymentService,
ICurrencyService, Store.GetBaseUri, StorefrontApi/CheckoutSessionsController
and ERP/Services/ErpCustomerMappingService. Reuse native order scope, status,
selected provider, actual OrderTotal, native provider activation, native
store origin and existing PNA configuration and REST adapter. No new
financial calculation, entity, table, settings or Core/Storefront changes.

The input snapshot must be created by the future trusted placement integration
from the committed OrderGuid/customer/store/accepted base-currency total.
Do not bind it from a request, infer historical denomination from the current
currency setting or use Order.CustomerCurrencyCode as the base currency.
Existing orders lacking a trusted placement snapshot cannot be initiated.

1. In a separate clean SQL Server scope, check native provider activation.
2. Serializable reservation: read the owned order and same-key attempt, check
   the payable order and existing reservation, load exact merchant settings,
   and persist Created. Unique indexes enforce order/key and active ownership.
3. Separate serializable claim: re-read scoped order, attempt and merchant
   version; resolve the credential and native HTTPS callback origin; persist
   Initiating and commit. Revision and unique constraints prevent double claims.
4. Only the successful claimant sends one NormalSale HTTP request, without a
   database transaction. A lost commit response or failed claim must not send.
5. In a new short transaction, record the returned authority and verify the
   claimed revision. Publish no redirect until the result is committed.
   If the order has changed or been cancelled, retain the authority and
   reservation in Unknown. An ambiguous/error response also becomes Unknown.
   Cancellation uses a bounded independent cleanup token. If persistence fails,
   the durable Initiating state blocks another request.
6. Same-key retries return the existing outcome without a new bank call.
   Different keys cannot bypass a held reservation. No token expiry or negative
   bank code is guessed. No replay URL is returned because its lifetime is not
   confirmed; the future callback/status/reconciliation flow must address this.

The SQL transaction locks do not synchronize all native admin order mutations
during HTTP. Final settlement must recheck the native order and coordinate
native admin/OData writes before activation. A Created attempt can be resumed
only with its identical trusted snapshot and key. Deadlock/constraint/commit
errors propagate; callers may query/retry the SAME key but must never retry
an ambiguous bank write. An abandoned or uncertain attempt cannot be released
automatically. Neither Confirm nor native Paid nor outbox events are invoked.

Added policy and opt-in SQL Server integration tests; use a local isolated SQL
Server via BONAK_PAYMENT_TEST_SQLSERVER (fresh and migrated schema). No real
PSP is contacted by tests. Build/test execution and real provider contract
remain unverified. The next phase is callback correlation and durable confirm
observation, followed by verified settlement and public checkout integration.

## Phase 5 — callback correlation and durable confirm observation

Reuses the existing PNA coordinator, REST client, credential resolver,
PaymentAttempt and native SmartDbContext; no second payment service or new
table. Adds nullable confirmation-claim/observation columns to the existing
PaymentAttempt through a forward-only migration guarded per column (fresh
model creation and upgraded schema). No default value invents financial
evidence. The existing VerifiedOnUtc and ReferenceId are reserved for genuinely
verified evidence, not provisional confirmation responses.

- A callback token is untrusted. The provisional parser accepts one token
  only; duplicate names/values (including case aliases) and invalid token
  formats are rejected. Ignore callback amount, success flag and RRN. A future
  controller must use one documented transport (never merge query and form),
  enforce body limits, no request logging, HTTPS and native trusted store
  resolution. It must not expose internal outcomes, tokens or ownership.
- ConfirmCallbackAsync correlates the persisted public ID, trusted store,
  exact provider and stored authority (constant-time byte comparison). It
  does not accept a replacement token or customer-supplied merchant account.
- A serializable transaction claims Verifying and records
  ConfirmationStartedOnUtc before HTTP. Only one claim can send Confirm;
  repeated callbacks, crashed claims and timeouts cannot replay it. No bank
  call if commit fails or credential scope/version cannot be resolved.
- Record status, correlated RRN and actual positive reported amount (including
  mismatches) independently in a new transaction. No amount synthesized from
  the order. The matching flag is wire consistency, not proof of payment.
  Even status 0/2 with a matching token and amount remains Unknown; the order
  reservation is held, native order remains unchanged. Missing/ambiguous or
  nonmatching evidence requires reconciliation. No fabricated negative code
  releases the reservation.
- Observe correlated payments even when the provider is subsequently disabled
  or native order edited/cancelled; a later settlement phase must check those
  conditions and native admin races. An already verified payment is never
  downgraded by another callback. Confirmation observations must not be used
  as uniquely accepted settlement references.
- No controller or public callback route, DI registration of the coordinator,
  automatic retry, payment activation, Paid or outbox write is added here.
  The public sample does not establish whether pre-payment/cancel callbacks
  may arrive or whether a Confirm call is safe for them. A public callback
  could otherwise consume the one claim prematurely. Confirm the contracted
  callback semantics, inquiry and amount binding before wiring the route.
  Legacy unclaimed attempts in Unknown/Verifying from earlier versions need
  review before any live enablement; there have been no live calls in this
  development flow. Production activation remains blocked.

Added domain, callback parser and local-only SQL Server tests for observation,
replay and invalid correlation; updated the existing fresh/migrated fixtures.
Build, migration execution and tests remain unverified in this environment.

## Phase 6 — native order settlement boundary (not activated)

Native reuse audit: inspected OrderProcessingService.Payment.MarkOrderAsPaidAsync,
OrderProcessingService.CheckOrderStatusAsync/SetOrderStatusAsync, DbContextScope,
Order.cs native reference fields, ICurrencyService, EventPublisher,
CreateAttachmentsConsumer, admin OrderController and OData OrdersController.
The existing native MarkOrderAsPaidAsync changes PaidDateUtc and PaymentStatus,
runs order-status transitions, notes, reward points, gift cards, queued messages
and publishes OrderPaidEvent. Do not duplicate those behaviors.

PardakhtNovinSettlementService only consumes an already independently verified
PaymentAttempt (Succeeded, VerifiedOnUtc, authoritative ReferenceId, original
authority and exact IRR amount). The provisional Confirm adapter still leaves
Unknown; it cannot reach this path. No new table, payment engine or direct
Paid assignment. Two nullable fields on the existing attempt bind original
OrderGuid and CustomerId at reservation. Legacy rows remain null and cannot
be automatically settled; no backfill from mutable orders. The forward-only
migration checks each column for fresh-install compatibility.

The internal service checks the trusted store, native order identity, amount,
base currency, payment method and native unpaid state in an independent
serializable SQL Server transaction. Conflicting paid/cancelled/edited orders,
missing original identity, changed base currency and duplicate references
remain verified but require reconciliation. It never refunds or overwrites
an already-paid order. The existing native AuthorizationTransactionId receives
the token and CaptureTransactionId receives the verified RRN. It stages
Applied and calls MarkOrderAsPaidAsync exactly once on the same scoped
SmartDbContext; native SaveChanges calls and the final SaveChanges are within
the outer transaction. The existing filtered unique applied index remains
the database guard. Do not publish a second OrderPaidEvent. Retrying an
already applied attempt returns the historical result, not a second payment.

IMPORTANT: native admin and OData writers can currently load a stale order
before this transaction and update it afterward; the serializable module
transaction alone does not close that race. The native EventPublisher can
execute subscribers before commit, including fire-and-forget consumers;
external effects cannot be undone by SQL rollback. The real same-scope
resolution, consumer inventory, post-commit/outbox semantics and stale
native-writer concurrency must be audited and tested before production.
The settlement service remains unregistered, no endpoint invokes it, and
the provider hard block remains. Outbox integration is a separate phase;
no parallel outbox or duplicate native event introduced here.

SQL fixtures cover fresh and migrated tables, mock native service invocation,
rollback after native SaveChanges, repeated application and conflict handling.
The mock does not verify the actual native service or external consumer
effects. Build, SQL migrations and tests have not run in this environment.
No real bank calls or financial writes were performed.

## Phase 7 — transactional payment applied outbox

Native Reuse Audit (target branch 2418b78):
Requirement | Native source | Decision | Verification
--- | --- | --- | ---
Transactional event | Messaging/Contracts/IOutboxPublisher.cs, Services/OutboxPublisher.cs, Messaging/README.md | Reuse scoped publisher; enqueue after native payment succeeds and before the outer settlement commit | SQL rollback, unique message conflict, read-back
Identity and delivery | Messaging/Domain/OutboxMessage.cs, Services/LocalMessageTransport.cs, MessageHandlerRegistry.cs, MessageHandlerInvoker.cs | Reuse unique MessageId and local inbox fan-out; no new queue or worker | Stable envelope unit tests and actual local transport SQL test with test subscription
Native order events | Core/Checkout/Orders/Services/OrderProcessingService.Payment.cs, BonakMarket/Events/EventPublisher.cs, dev-docs/framework/platform/events.md | Preserve native MarkOrderAsPaidAsync and its OrderPaidEvent; durable payment.applied is a distinct fact, not a second invocation | Mock native call once; real native side-effect audit still pending
Module dependency | module.schema.json, BonakMarket.Build/BonakMarket.Module.props, dev-docs/compose/modules/deploying-modules.md | Explicit project reference and DependsOn Messaging | Build and host module resolution required

The settlement service now requires the existing scoped IOutboxPublisher.
After native settlement, stage payment.applied v1 in the same outer SQL
transaction, save, and read back the order, attempt and exact pending event
before committing. The event identity is the attempt PublicId, reserved
exclusively for this event type; the native unique index prevents duplicates.
AlreadyApplied does not publish again. Legacy applied rows without an event
are not silently backfilled; reconcile separately if needed.

Payload is restricted to public payment ID, native order ID and original
OrderGuid, store ID, exact integer base amount and IRR currency code. No
bank token, RRN, PIN, customer ID, or merchant credentials. Use the existing
local destination, store scope and order partition. The original native
OrderPaidEvent is not replayed by this module.

No business subscriber is registered yet. Messaging intentionally rejects
unregistered types/versions rather than silently dropping them. Register
real downstream subscriptions (ERP, notifications, or other agreed business
consumer) consistently before enabling the payment flow; no dummy success
handler. The integration test exercises existing local transport using a
test-only subscription. External ERP/SMS effects require their own durable
idempotency and reconciliation strategy; do not make those calls in the
local handler transaction.

This phase does NOT solve native pre-commit event dispatch: EventPublisher
can invoke ordinary and fire-and-forget consumers before the settlement SQL
commit. Also, native admin/OData stale order writes are not fenced by the
module. These must be resolved/audited with permission before live use.
No global publisher replacement, no Core/OData/ERP/Messaging edits, no new
migration or table. The settlement and callback coordinator remain
unregistered and the native provider remains hard-blocked.

Tests authored for both fresh and payment-upgraded SQL schema (Messaging
schema provisioned via native model in both variants), including real outbox
publisher, commit/rollback, idempotency, conflict, private payload and local
transport. Build, migration/test execution and module dependency resolution
are not verified in this environment.

## Phase 8 — Storefront payment API contract (guarded)

Native Reuse Audit (target branch 22ba918):
Requirement | Native source | Decision | Verification
--- | --- | --- | ---
JWT only, HTTPS, customer/store and permissions | StorefrontApi/Controllers/StorefrontController.cs, Security/StorefrontAuthorizationFilter.cs, Permissions.cs; Identity/Security/CustomerApiBearerMiddleware.cs | Inherit the native Storefront controller and filter, use canonical routes and existing Orders/Checkout permissions; explicit HTTPS check | Contract tests, actual host bearer/guest/cookie smoke still required
Order ownership | StorefrontApi/Security/StorefrontScope.cs and Queries/OrderQueries.cs; Core/Checkout/Orders/Extensions/OrderQueryExtensions.cs | Reuse native ApplyStandardFilter and join original bound ownership with current nondeleted order | SQL scope and changed order identity tests
Paging and status | StorefrontApi/Models/StorefrontModels.cs, Queries/NativePaging.cs, Services/OrderStatusMapping.cs | Reuse PageRequest/PageDto, native ToPagedList (NativePaging is internal) and OrderStatusMapping.Payment | SQL page and response tests
API documentation | StorefrontApi/Swagger/StorefrontSwaggerConfiguration.cs and StorefrontOperationFilter.cs | Inherit storefront group and path conventions | Contract tests and real Swagger smoke
Placement and eligibility | dev-docs/framework/web-api/checkout-sessions.md, offline-checkout-confirmation.md, order-details-and-payment-status.md; StorefrontApi/Controllers/CheckoutSessionsController.cs, Services/OfflineCheckoutEligibility.cs | Preserve existing offline-only confirmation; no trusted online placement snapshot or verified bank contract yet | No online placement or bank invocation in this phase

Routes (customer JWT, current store, HTTPS):
- GET /api/storefront/v1/orders/{orderId}/payments?page=1&pageSize=20:
  native paging; 404 for nonexistent/inaccessible order.
- GET /api/storefront/v1/payments/{paymentId}: public GUID; 404 for
  nonexistent/inaccessible attempts.
- POST /api/storefront/v1/orders/{orderId}/payments: requires nonempty UUID
  Idempotency-Key header; no body. Returns an existing owned same-key payment
  only; 503 online_payment_unavailable otherwise. It cannot create an attempt
  or contact the bank. 400 for invalid key, 404 for inaccessible order.
  Never switch keys to bypass a reservation.

DTO contains payment ID, order ID, provider, original integer IRR amount,
currency, stable attempt/application codes, native order payment status,
isOrderPaid (native exactly Paid), reconciliation indicator, timestamps and
nullable redirectUrl. RedirectUrl is always null until safe issuance is
enabled; a successful bank attempt is not equivalent to a paid order. Legacy
attempts without bound original ownership are excluded. No credentials,
RRN, authority, merchant IDs, idempotency key or customer IDs returned.
GET operations never initiate, confirm or mutate; use existing native
/orders/{id}/payment-status for fulfillment and refund state.

The controller lives in PaymentGateway and depends on StorefrontApi via native
module dependency metadata; no changes to StorefrontApi/Core/OData, no
circular dependency, no new entity or migration. The existing native online
provider hard block, unregistered bank coordinator/settlement service and
absence of public callback remain. This is intentionally a read/recovery
API contract, not live checkout. To enable initiation, the existing
checkout review/confirmation flow must be extended with explicit approval
and persist the trusted original IRR placement snapshot (not the latest
mutable draft or current currency). Then wire provider-specific eligibility,
post-placement initiation, safe redirect, callback and reconciliation only
after official PNA semantics, native event/concurrency gates, real consumer
subscriptions and integration tests are verified. No speculative online
checkout clone or new front-end breaking changes.

Added contract tests and SQL ownership/paging tests. Build, SQL tests,
actual module loading and Swagger discovery are not executed here.

## Phase 9 — read-only reconciliation monitoring

Native Reuse Audit (target branch d1f434c):
Requirement | Native source | Decision | Verification
--- | --- | --- | ---
Periodic review | dev-docs/framework/platform/scheduling.md, Messaging/Tasks/MessagingCleanupTask.cs, ERP/Tasks/ErpSynchronizationTask.cs | Reuse ITask, ITaskStore, native installation and scheduling; no worker | Host registration and task execution smoke
Operator worklist | Messaging/Controllers/MessagingAdminController.cs, Views/MessagingAdmin/Queue.cshtml, Services/MessageAdminQueries.cs | Reuse native DataGrid, GridCommand, bounded paging and localized labels; fixed oldest-first ordering | Razor/grid smoke and SQL paging
Access | dev-docs/framework/platform/security.md, existing PardakhtNovinController, Core/Checkout/Permissions.Checkout.cs | Native admin, explicit selected store, PaymentMethod.Read plus Order.Read, HTTPS and antiforgery on POST | Admin ACL and cross-store test
Payment evidence | PaymentAttempt and its existing reconciliation index | Read-only query, no extra table, queue, retry or change to financial state | Fresh and migrated SQL fixtures

Admin: /Admin/PardakhtNovin/Reconciliation, linked from provider settings.
The grid exposes the existing numeric attempt identity (provisional PNA invoice
ID), public payment ID, order ID, base amount and currency, review reason,
bank response code/reported amount and reservation state, and UTC update time.
No PIN, token, RRN, raw callback, customer or merchant identifiers. Store scope
is obtained from native admin selection, never an arbitrary request store ID.
Requires both payment-method and order read permissions. No resolution
action, no bank calls and no manual mark-paid or release.

The worklist immediately flags Unknown, verified-but-unapplied and RequiresReview.
Operational age thresholds are 2 minutes for Initiating/Verifying, 10 minutes
for Created and 30 minutes for AwaitingPayment (or recorded local expiry).
These are review thresholds, not provider expiry or final status. Never
change an in-flight revision or reservation based on age. The read-only
native task runs every 15 minutes by default and logs only an aggregate
unresolved count when nonzero, across this tenant's stores. It does not
persist a separate monitoring history. Use the existing native task manager
to pause or change schedule. Re-register task and import locale resources
for already installed development copies through native module upgrade
procedure; no destructive reinstall required.

Public PNA REST examples do not establish an authoritative inquiry contract
or definitive negative/final settlement semantics. No guessed inquiry,
confirm replay, refund, retry, or automatic release is implemented. A
future verified read-only PSP inquiry adapter must establish exact account,
invoice, authority, amount/unit, final status and RRN before domain mutation.
Provider remains hard-blocked. No Core, StorefrontApi, OData, ERP or Messaging
changes, new entities or migration. SQL tests written for stale detection,
scope, amount mismatch, verified unapplied and nonmutation; build, Razor,
migration and SQL execution remain unverified.

## Phase 10 — native checkout placement evidence and payment handoff boundary

Native Reuse Audit (target branch ad647f6):
Requirement | Native source | Decision | Gap / verification
--- | --- | --- | ---
Accepted amount and currency | StorefrontApi/Controllers/CheckoutSessionsController.GetReview/Confirm; Core/Checkout/Orders/Services/OrderProcessingService.PlaceOrder; ProcessPaymentRequest.ExpectedOrderTotal; Money.Currency | Preserve native calculation and accepted amount guard; use actual calculated Money denomination | Core final amount guard checks amount, not denomination; live provider must also validate actual base currency inside native placement
Durable evidence | StorefrontApi/Services/CheckoutAttempt, CheckoutDraftStore; Core/Common/Domain/GenericAttribute, EntityWithAttributes | Stage a versioned per-order-GUID evidence record in existing GenericAttribute, in the same serializable reservation transaction | Latest attempt is overwritten on subsequent checkout; permanent per-order accepted quote is missing. No new table. Rollback, scope and duplicate tests.
Order to payment handoff | native ApplyStandardFilter; PaymentGateway/PardakhtNovinAttemptPolicy and coordinator | Resolve committed owned pending order and exact original evidence into existing snapshot | Reject old orders without evidence, altered amount, changed owner/provider/currency, paid orders. Unit and SQL tests.
Checkout eligibility and bank start | StorefrontApi/Services/OfflineCheckoutEligibility/Policy; Native PaymentMethodBase | Keep exact offline allowlist and hard PNA block | Do not permit a production order or bank charge until PNA contract, final currency guard, callback, settlement/concurrency and delivery gates pass.

Narrow StorefrontApi change: its existing confirm reservation now stages an
immutable-per-session accepted quote receipt before PlaceOrderAsync. This also
records evidence for currently supported offline orders, so a later provider
cannot infer historical currency from a mutable customer display setting.
The record is scoped to native customer and store with order GUID in its key,
uses the existing GenericAttribute store, and is not exposed as a DTO. It is
evidence of an accepted quote, not proof that an order was committed or paid.
No automatic expiry/backfill; abandoned/rejected reservations can retain
evidence and must never authorize initiation without a matching committed order.
Stage requires the existing serializable transaction; duplicates or malformed
records fail closed. Admin/native writers with generic attribute access remain
trusted; retention and tamper review are required before production.
The new PNA resolver uses native owned order query, exact provider, evidence and
existing payable policy. It is registered but not wired to the public POST;
that endpoint still returns 503 for new attempts. No network request, new
provider activation or change to offline eligibility. Native final amount
is recalculated before provider processing; actual primary-currency identity
at that boundary still needs to be enforced before the online allowlist can
be extended. No Core/OData/Messaging/ERP edits, new tables or migrations.
Build, real placement/SQL tests and online activation remain unverified.

## Phase 11 — unified gateway administration and Zarinpal configuration

Native Reuse Audit (target 76a7d1b):
Requirement | Source | Decision | Verification
--- | --- | --- | ---
Unified dashboard | MultiSms/AdminMenu.cs, Module.cs, Views/MultiSms/Configure.cshtml; Web/Areas/Admin/Views/Shared/Layouts/_ConfigureModule.cshtml | Native menu and module configuration, server-rendered accessible provider tabs, responsive cards, independent forms; no front-end framework | Real Razor, RTL, keyboard and POST smoke
Native activation/order | Core/Checkout/Payment/Service/IPaymentService.cs, Web/Areas/Admin/Controllers/PaymentController.cs | Show native enabled state and link to Payment/Providers; no parallel enabled flag, fee, priority or automatic failover | Actual admin provider discovery and hard-block tests
Credentials | PaymentGateway/Providers/PardakhtNovin/PardakhtNovinConfigurationService, Core/Platform/Configuration/Services/SettingFactory.cs, SettingQueryExtensions.cs | Extract existing exact-store persistence/serialization/history and version checks into one shared MerchantCredentialStore; preserve PNA setting keys and protection purpose, separate Zarinpal keys/purpose | PNA regression, two-provider coexistence and protection tests
Access | dev-docs/framework/platform/security.md, AdminController, previous PNA configuration | Read/Update permissions, server-side selected store, HTTPS, no-store, antiforgery, write-only inputs; no query-string secrets | Host ACL, stale form and no secret echo tests
Provider | dev-docs/framework/platform/modularity-and-providers.md, creating-a-payment-provider.md; existing PNA provider and filter; public Zarinpal SDK/examples | Native Payments.Zarinpal identity and configuration only; validate canonical 36-character merchant UUID; no REST calls yet | Format tests, native hard-block test

Admin entry: /Admin/PaymentGatewayAdmin/Configure (provider=pna or zarinpal).
Both native provider Configure links and the module configuration action lead
to this page. The old PNA Configure GET redirects to the unified view; the
legacy POST is retained for stale forms. Reconciliation remains available
through its existing controller. Individual settings are not bundled into
a single cross-provider update. Each provider has a separate merchant identity,
configuration version and ciphertext, and one configured store per installation;
existing PNA settings need no migration. The existing payment history freeze
applies per provider. No secret is rendered or returned by the new model.
Native activation state is distinct from credential readiness and actual
availability. Both providers remain excluded and hard-blocked.

Only PNA CorporationPin and Zarinpal Merchant ID are accepted in this phase.
No guessed endpoints, test payment, arbitrary callback URL, sandbox toggle,
automatic routing, or direct live activation. Amount unit and callback are
server-controlled, not admin-entered URLs/amount conversions. Zarinpal
REST adapter, credential resolver for bank calls, and final contract remain
future implementation. No Core, StorefrontApi, SMS, ERP, OData, schema or
CI modifications. Existing localization imports require resource refresh for
already-installed copies. No real bank call is made.

Build and Razor/SQL execution remain unverified: the editing environment has
no .NET SDK and local Git network access fails. Tests are authored, not run.

Follow-up review: the main BonakMarket.sln did not include PaymentGateway
even though the Core test project referenced it. The native deployment guide
and Nuke Build.cs build the solution for module artifacts. Add PaymentGateway
under the existing Modules solution folder with the same Debug,
DebugNoRazorCompile and Release configuration mapping as Messaging; no CI
script, output directory or packaging change. Check actual solution build.

The unified dashboard also links to /Admin/PaymentGatewayAdmin/History,
a read-only native DataGrid history for all recorded attempts (all, PNA,
or Zarinpal provider filter). It shows bank and order application states
separately, exact base amount, and timestamps, scoped to the selected store.
Like reconciliation, it requires both payment-method and order read permissions;
POST grid requests use native antiforgery, bounded page size and fixed ordering.
Uses the existing PaymentAttempt entity only; no new storage or bank requests.
Reconciliation remains PNA-specific until Zarinpal processing is implemented.
Added SQL history query test; execution and UI smoke remain unverified.

## Phase 12 — Behpardakht Mellat (guarded)

Native Reuse Audit:
Requirement | Native source | Decision | Verification
--- | --- | --- | ---
Provider discovery | PaymentMethodBase, IConfigurable, existing ZarinpalProvider | New native identity, reuse availability filter | Credential/provider tests
Merchant settings | MerchantCredentialStore, native SettingFactory | Reuse exact-store encrypted versioned bundle and history freeze | Credential scope tests; SQL integration pending
Admin and history | PaymentGatewayAdminController, Configure/History views, PaymentHistoryQueries | Extend existing tabs and filters, no new admin system | Razor and permission smoke pending
Bank transport | existing PNA adapter, PaymentAttempt | Provisional SOAP wire adapter, no parallel payment table or worker | Merchant WSDL and mocked transport tests pending

Terminal ID, username and password are saved together as a protected native setting. SOAP request, verify, settle and inquiry methods are isolated and unregistered; raw response is not proof of settlement. Public legacy contract references: https://github.com/navidkianoosh/behpardakht and https://github.com/mavinoo/BankMellat. Confirm current merchant-specific WSDL, SOAP binding, time zone, return codes, reference binding and exact amount semantics before any activation. A browser POST handoff with RefId, durable verification/settlement evidence, callback validation and inquiry recovery are not wired. No bank calls, automatic retry or fallback, checkout activation, new migrations or Core changes. Existing shared payment activation gates remain. Build and tests not executed in this environment.


### Behpardakht follow-up review

Use the existing provider and credential settings; no new schema. A typed,
bounded SOAP adapter validates a persisted whole-rial, reserved attempt with
original customer/order identity. Match callback RefId case-sensitively and
SaleOrderId against the original numeric attempt ID before making a server
confirmation request. SaleReferenceId is a candidate, not payment proof.
The typed request result represents a form POST token, never a query redirect.
Wire return codes for Verify, Settle, VerifySettle (documented in PGW Tech Doc
v1.39, December 2025) and Inquiry are observations, not proof of final payment.
No call is wired to native checkout or a public callback. Confirm exact
merchant WSDL, SOAP binding, server origin, amount binding and final response
semantics, unique invoice namespace and durable callback/settlement workflow
before enabling. The fixed service endpoint is based on public examples.
No automatic retries, refund or reversal. Configure registered typed client
with bounded response, no redirects, cookies or HTTP logging; resolve only
the original protected credential version. Added fake HTTP tests covering
wire amount/date, XML escaping, malformed tokens, DTD rejection, HTTP failure,
callback mismatch, unchanged reservation and no payment status mutation.
Build and tests remain unexecuted.
