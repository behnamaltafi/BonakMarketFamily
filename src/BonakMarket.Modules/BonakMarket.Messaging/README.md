# BonakMarket.Messaging

Phases 1–2, SQL Server only. Durable receipt and local transport are implemented.
Not ready for production delivery: worker claims, handler transactions, retries,
external effects and administration are not yet implemented.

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
The executor is not a worker and does not yet provide a handler transaction.
Do not invoke business handlers directly in production until phase 3 is ready.

## Native reuse audit (develop / feature branch)
Requirement | Native source | Decision | Verification
--- | --- | --- | ---
Module loading/model | StorefrontApi/Startup.cs, ERP/Startup.cs, BonakMarket.Core/Data/SmartDbContext.cs, BonakMarket/Data/HookingDbContext.cs | Native starter, model assembly, BaseEntity | Build and install module
Atomic enqueue | BonakMarket/Data/DbSaveChangesOperation.cs, HookingDbContext.cs, DbContextScope.cs | Same context; explicit enqueue, no post-commit bridge; defer optional hooks until failure behavior is verified | SQL rollback and identity tests
Local events | BonakMarket/Events/EventPublisher.cs, dev-docs/framework/platform/events.md | Preserve native in-process events; no global replacement | Regression tests
Schema | dev-docs/framework/platform/database-migrations.md | FluentMigrator, module-owned tables; non-destructive down | Fresh/repeated migration on SQL Server
Scheduler | BonakMarket.ERP/Tasks/ErpSynchronizationTask.cs | Native ITask/ITaskStore available; evaluate cadence versus worker requirements in phase 3 | Scheduler/worker lifecycle tests
Duplicate keys | BaseEntity and EF mappings | Unique message and per-consumer keys | Concurrent duplicate delivery tests
Delivery | Core/Platform/Messaging/Services/QueuedEmailService.cs, ERP/Services/ErpOperationRunner.cs | Preserve native email queue; reuse scoped SmartDbContext and ExecuteUpdateAsync; new generic atomic fan-out only | SQL rollback, lease and duplicate receipt tests
Handler registration | Native IEventPublisher/IConsumer (non-durable), module Startup DI | Preserve native events; use explicit keyed scoped DI for durable consumers only | Registration and typed invocation tests

The full target-branch tree (7,723 entries at the phase 2 review) was inspected for inbox/outbox and messaging-related paths. MultiSms DevelopmentSmsInbox is ephemeral and development-only. Core QueuedEmailService is email-specific and remains unchanged. No separate generic durable inbox/outbox was found by this path audit; inspect producer transaction call sites before integration. Validation, exact version routing, typed scoped invocation and duplicate identity unit tests have been authored in BonakMarket.Core.Tests. Opt-in SQL Server tests now cover atomic producer rollback/commit, local fan-out, conflict rollback, stale leases, duplicate receipt and concurrent receipt. Set BONAKMARKET_MESSAGING_TEST_SQLSERVER to a dedicated test server connection with create/drop database permission; tests create a random database and delete it. The fixture uses native SmartDbContext save/model conventions with only messaging entities plus a test business record, and EF EnsureCreated for isolation. It does not validate the actual FluentMigrator migration or full host startup. Autofac keyed scope verification remains required. Build, SQL migrations and tests have not run in
the editing environment. No existing ERP, identity, storefront or core code is changed.

## Remaining phases
3. Atomic claims, fenced leases, crash recovery, retry and dead letters, safe ordering and shutdown.
4. Native admin settings, permissions, history, dashboard and controls.
5. Retention and redaction, production SQL Server and BDD tests.
6. ERP integration and reconciliation with verified idempotency.
7. Optional external transport.
