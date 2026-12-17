# BonakMarket.Messaging

Phases 1–5, SQL Server only. Durable receipt, local transport, fenced claims,
local handler transactions and worker retry are implemented in code. Not yet
production-verified; external effects are not implemented. Phase 4 admin and phase 5 retention/monitoring code are present.

## Transaction boundary
Resolve IOutboxPublisher in the same scope as SmartDbContext. Enqueue only stages a
row; it never calls SaveChanges. Persist business changes and the row with the same
SaveChanges or explicit database transaction. If an identity is generated first, use
an explicit transaction spanning both saves. A post-save event alone is not atomic.
Use an explicit stable message ID across ambiguous producer retries. Do not write
credentials, OTPs, tokens or unnecessary personal data into the envelope.

InboxStager is internal and requires a transaction. The database enforces
one row per (MessageId, ConsumerName). Identical deliveries are accepted without
resetting state; changed immutable envelopes fail with message_identity_conflict.
Assumes one
database per tenant; shared-database tenancy needs a verified tenant discriminator
before use. StoreId is context, not a tenant security boundary.

## Local transport and typed consumers
Register with AddMessageHandler<TMessage, THandler>("customer.registered", 1,
"erp.customer-sync"). Consumer names are lowercase ASCII and stable across
deployments. Contracts are explicit logical names and versions, not CLR names.
Registration must be identical across workers. An unknown type/version or
consumer is an error; it is never acknowledged or silently dropped.

Use MessageDestinations.Local when enqueueing a local event. LocalMessageTransport
takes an already claimed message ID and lock ID. In one serializable transaction
it validates the lease, resolves subscriptions, marks Published and stages every
consumer inbox row. A failed operation rolls back the status and the inserts.
Concurrent receipt can produce a SQL deadlock; the caller must retry in a fresh
scope, and must not acknowledge failed calls. IInboxReceiver accepts only
registered consumers and commits before returning. Duplicate receipts preserve
existing state. Payload and immutable metadata must be byte-for-byte stable as
strings; a null schedule means immediately available on first receipt.

Delivery uses a fresh dedicated SmartDbContext (no ambient transaction or tracked
entities). This protects caller business changes. No external API is called
inside the delivery transaction. Handler invocation is typed and uses keyed
scoped DI only at the composition boundary; no arbitrary type deserialization.
## Worker, retry and recovery
The module uses the native ApplicationInitializedEvent and lifetime scope accessor.
The native scheduler polls in whole minutes, which cannot satisfy the agreed
five-second dispatch interval. A module-owned BackgroundService therefore waits
for native application initialization (first HTTP request), then runs bounded
batches with at most MaxConcurrentHandlers shared across the two queues.
Host recycling or IIS idling pauses execution; always-on hosting is required.
No work runs during installation or before the module is initialized.

Claim selection is a bounded candidate read followed by a guarded SQL UPDATE
with every due/ownership predicate. Only one competing update can succeed.
All lease checks and extensions use database UTC. Attempts are counted at claim,
including crash recovery. The worker renews the lease before work. Local inbox
processing takes a transactional write fence on the claimed row before invoking
the handler and retains it through commit; stale owners cannot commit. Local
transport uses its atomic delivery transaction. There is no periodic heartbeat
for external HTTP calls; that is deferred until an external handler policy is
designed. A handler timeout is cooperative and defaults to 60 seconds; lease
is at least timeout + 30 seconds.

Handlers must restrict effects to the same scoped SmartDbContext. The processor
commits business changes, newly staged outbox rows and Processed together.
Exceptions, cancellation and ownership loss roll back the transaction. External
HTTP, SMS, email or other nontransactional side effects are prohibited in these
local handlers. Do not commit the processor transaction or use a separate scope.
Request-based customer/store context is not initialized; use explicit envelope
and message IDs. The ERP integration phase must add safe external reconciliation.

Transient/local unknown failures retry with capped delays (30 s to 8 h) and
20% jitter; routing, malformed JSON and PermanentMessageException are terminal.
Failure updates are fenced and store safe codes, not exception text. Expired
claims are reclaimed if attempts remain; exhausted expired claims are moved to
DeadLetter. Disabling automatic retry pauses already scheduled retries and
dead-letters abandoned claims. Shutdown cancels active work and leaves claims
recoverable. Retry scheduling uses application UTC; clocks should be synchronized.

Optional partition ordering uses persisted row ID within StoreId + PartitionKey +
Destination (outbox) or ConsumerName (inbox). Pending, retry, processing and
dead-letter/review predecessors block later rows; successful or cancelled rows
do not. This preserves order among visible persisted rows, not producer commit
order across concurrent inserts. Strict business sequencing would require an
explicit producer sequence. Priority applies only among eligible partition heads.

Native ISettings is used at global store scope (0). Pause/resume, batch size,
concurrency, poll interval, lease, timeout, retry and ordering are read per tick.
Admin configuration UI and audit are provided by MessagingAdmin.

## Attempt journal
MessagingHistory persists each newly claimed attempt in the same transaction as
the claim. Success, retry and dead-letter completion update the corresponding
LockId in the same transaction as the queue state. Reclaim or terminal recovery
closes an abandoned attempt. Existing pre-migration attempts cannot be recovered
historically; the journal only covers new claims. No payload or exception text is
stored in worker history. Admin actions use separate entries without a LockId.

## Admin
System > Message management (fallback to Settings) provides dashboard, native
DataGrid with bounded paging and allowlisted sorting, filters, outbox/inbox and
dead-letter/review views, metadata-only details and paged attempt history.
Operator actions require separate permissions and antiforgery; bulk uses explicit
row IDs (up to 100), with a mandatory reason. The queue change and audit commit
together. Only pending/received, retry-scheduled or dead-letter rows can cancel;
only retry-scheduled/dead-letter rows can retry. Review and successful or active
rows cannot be manually retried. Retry preserves immutable envelope and prior
attempts; a separate allowance grants an additional attempt if exhausted.
No arbitrary replay, delete or raw payload/headers access. Phase 4 SQL Server tests cover immutable envelope identity after manual retry, actor audit, cancellation state guards, expired attempt history, and metadata-only filtering. Tests are authored but not executed. Read permission is
tenant-wide across stores; grant only to trusted operators. Configuration uses
global ISettingFactory, not store-specific settings. Admin activity tracking
is inherited from ManageController. Operator reason is stored verbatim and
must not contain secrets. German resources are not added per Persianization scope.

## Phase 4 native reuse audit
Requirement | Native source | Decision | Verification
--- | --- | --- | ---
Admin grid | Web/Areas/Admin/Controllers/LogController.cs, Views/Log/_Grid.Logs.cshtml, Web.Common/Models/DataGrid/GridCommandQueryExtensions.cs | Reuse GridCommand, GridModel, ToPagedList, datagrid; whitelist sorting and bound paging | SQL grid and Razor smoke
Permissions | dev-docs/framework/platform/security.md, StorefrontApi/Permissions.cs, Web.Common/Controllers/AdminController.cs | IPermissionProvider, PermissionAttribute and inherited antiforgery/admin guard | Role and POST tests
Settings | StorefrontApi/Controllers/StorefrontApiAdminController.cs, Core/Platform/Configuration/Services/ISettingFactory.cs | Use global store 0 and native persistence, clone settings before saving | Validation and worker settings test
Localization | dev-docs/framework/content/localization.md, MultiSms/Localization | Native localized displays and fa-ir/en-us resources | Import and RTL smoke
History | Core/Platform/Messaging/Services/QueuedEmailService.cs, MultiSms History | Preserve specialized queues; module-owned atomic attempt journal needed for fenced state changes | Claim and history rollback tests

## Retention and durable deduplication
The native hourly Messaging retention task redacts payload, headers and last
error of completed rows after 30 days and cancelled rows after 90 days (configurable).
It never deletes queue identities. In-place tombstones preserve the unique
MessageId and (MessageId, ConsumerName) constraints indefinitely. A versioned
content fingerprint checks duplicate payload/headers after redaction; all other
immutable fields remain unchanged. The fingerprint is not encryption or full
anonymization. Do not include personal data in route, source or partition keys.
Completed/cancelled rows cannot be replayed. Unresolved DeadLetter and
RequiresReview rows and all their diagnostics are retained until an operator
resolves them; no silent abandonment or partition unblocking. After redaction,
finished automatic attempt history older than 90 days may be deleted, but
operator audit remains. All cleanup is bounded and status-guarded; concurrent
cleanup is idempotent and can resume after interruption. Backup and SQL
transaction-log retention are separate operational policies. For an already
installed pre-phase-5 module, register the new task via the module upgrade
procedure before relying on scheduled cleanup.

## Monitoring and health
The dashboard reports due messages (before ordering and pause rules), expired
leases, redacted records, and the heartbeat of this web node. Admin
MessagingAdmin/Health is permission protected and returns only operational counts
and timestamps. The registered ASP.NET Core health check bonakmarket_messaging
is node-local, not a database or cluster health probe; an explicit host endpoint
mapping/exporter is required for external monitoring. An intentional pause is
healthy; stale/stopped heartbeat is unhealthy, and startup/tick failure degraded.
The BonakMarket.Messaging Meter exports claim/outcome counts, attempt duration,
retention counts and tick failures; only bounded queue/outcome dimensions are
used. Metrics are process-local best-effort, not an audit or durable total.
No new package, public HTTP endpoint or core change is needed.

## Phase 5 native reuse audit
Requirement | Native source | Decision | Verification
--- | --- | --- | ---
Cleanup lifecycle | dev-docs/framework/platform/scheduling.md, Core/Platform/Messaging/Tasks/QueuedMessagesClearTask.cs, ERP/Tasks/ErpSynchronizationTask.cs | Reuse ITask/ITaskStore; native email cleanup cannot preserve generic dedup identities | Task registration and isolated SQL cleanup tests
Retention settings | Native ISettingFactory, existing MessagingAdmin Configure | Extend global module settings | Boundaries and disabled cleanup
Observability | dev-docs/framework/platform/logging.md, native ILogger, existing dashboard | Reuse native logging and admin; add built-in .NET Meter and health check because no generic queue metric provider found by path audit | Health state and metric tests
Privacy | Existing MessageAdminQueries metadata projection | No new payload endpoint; redact terminal content while preserving immutable identity | Duplicate and conflict after redaction

## Native reuse audit (develop / feature branch)
Requirement | Native source | Decision | Verification
--- | --- | --- | ---
Module loading/model | StorefrontApi/Startup.cs, ERP/Startup.cs, BonakMarket.Core/Data/SmartDbContext.cs, BonakMarket/Data/HookingDbContext.cs | Native starter, model assembly, BaseEntity | Build and install module
Atomic enqueue | BonakMarket/Data/DbSaveChangesOperation.cs, HookingDbContext.cs, DbContextScope.cs | Same context; explicit enqueue, no post-commit bridge; defer optional hooks until failure behavior is verified | SQL rollback and identity tests
Local events | BonakMarket/Events/EventPublisher.cs, dev-docs/framework/platform/events.md | Preserve native in-process events; no global replacement | Regression tests
Schema | dev-docs/framework/platform/database-migrations.md | FluentMigrator, module-owned tables; non-destructive down | Fresh/repeated migration on SQL Server
Scheduler | BonakMarket/Scheduling/Services/DefaultTaskScheduler.cs, Engine/Initialization/ApplicationInitializerMiddleware.cs, Engine/DefaultLifetimeScopeAccessor.cs | Native one-minute scheduling cannot meet 5-second requirement; use module BackgroundService and native readiness/scope | Host readiness, shutdown, scope and concurrent claim tests
Duplicate keys | BaseEntity and EF mappings | Unique message and per-consumer keys | Concurrent duplicate delivery tests
Delivery | Core/Platform/Messaging/Services/QueuedEmailService.cs, ERP/Services/ErpOperationRunner.cs | Preserve native email queue; reuse scoped SmartDbContext and ExecuteUpdateAsync; new generic atomic fan-out only | SQL rollback, lease and duplicate receipt tests
Handler registration | Native IEventPublisher/IConsumer (non-durable), module Startup DI | Preserve native events; use explicit keyed scoped DI for durable consumers only | Registration and typed invocation tests

The full target-branch tree (7,723 entries at the phase 2 review) was inspected for inbox/outbox and messaging-related paths. MultiSms DevelopmentSmsInbox is ephemeral and development-only. Core QueuedEmailService is email-specific and remains unchanged. No separate generic durable inbox/outbox was found by this path audit; inspect producer transaction call sites before integration. Validation, exact version routing, typed scoped invocation and duplicate identity unit tests have been authored in BonakMarket.Core.Tests. Opt-in SQL Server tests now cover atomic producer rollback/commit, local fan-out, conflict rollback, stale leases, duplicate receipt and concurrent receipt. Set BONAKMARKET_MESSAGING_TEST_SQLSERVER to a dedicated test server connection with create/drop database permission; tests create a random database and delete it. The fixture uses native SmartDbContext save/model conventions with only messaging entities plus a test business record, and EF EnsureCreated for isolation. It does not validate the actual FluentMigrator migration or full host startup. Phase 3 adds retry policy, settings bounds, actual Autofac keyed registration and SQL Server tests for concurrent claim, stale owner, expired final attempt, partition ordering, retry eligibility, and atomic handler success/failure including child outbox. Worker host lifecycle and full startup verification remain required. Build, SQL migrations and tests have not run in
the editing environment. No existing ERP, identity, storefront or core code is changed.

Phase 5 includes NUnit health and fingerprint tests, Given/When/Then SQL Server
retention scenarios and their Gherkin specification. The existing test project
uses NUnit; the feature file is a specification, not a separately executed
Reqnroll suite. No Reqnroll dependency was added. Authentication/credential
header names are rejected at validation; this is defense in depth, not a
general-purpose secret detector. Producers must still use data-minimized payloads.

Run module-specific tests with:
`dotnet test test/BonakMarket.Messaging.Tests/BonakMarket.Messaging.Tests.csproj -c Release`

Run the remaining cross-module SQL integration fixture with:
`dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj -c Release --filter FullyQualifiedName~LocalDeliverySqlServerTests`
Set BONAKMARKET_MESSAGING_TEST_SQLSERVER for real isolated database scenarios.
Build, actual FluentMigrator upgrade, full host startup, role/antiforgery
integration, test coverage measurement and SQL test execution remain
mandatory pre-production gates.

## Remaining phases
6. ERP integration and reconciliation with verified idempotency.
7. Optional external transport.
