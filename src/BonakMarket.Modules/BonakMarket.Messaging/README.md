# BonakMarket.Messaging

Phase 1 foundation, SQL Server only. Not ready for production delivery: no workers,
transport, acknowledgement, automatic retries, external effects or administration yet.

## Transaction boundary
Resolve IOutboxPublisher in the same scope as SmartDbContext. Enqueue only stages a
row; it never calls SaveChanges. Persist business changes and the row with the same
SaveChanges or explicit database transaction. If an identity is generated first, use
an explicit transaction spanning both saves. A post-save event alone is not atomic.
Use an explicit stable message ID across ambiguous producer retries. Do not write
credentials, OTPs, tokens or unnecessary personal data into the envelope.

InboxStager is internal and does not acknowledge messages. The database enforces
one row per (MessageId, ConsumerName). Duplicate acceptance, payload conflict
detection and atomic local fan-out belong to the transport phase. Assumes one
database per tenant; shared-database tenancy needs a verified tenant discriminator
before use. StoreId is context, not a tenant security boundary.

## Native reuse audit (develop / feature branch)
Requirement | Native source | Decision | Verification
--- | --- | --- | ---
Module loading/model | StorefrontApi/Startup.cs, ERP/Startup.cs, BonakMarket.Core/Data/SmartDbContext.cs, BonakMarket/Data/HookingDbContext.cs | Native starter, model assembly, BaseEntity | Build and install module
Atomic enqueue | BonakMarket/Data/DbSaveChangesOperation.cs, HookingDbContext.cs, DbContextScope.cs | Same context; explicit enqueue, no post-commit bridge; defer optional hooks until failure behavior is verified | SQL rollback and identity tests
Local events | BonakMarket/Events/EventPublisher.cs, dev-docs/framework/platform/events.md | Preserve native in-process events; no global replacement | Regression tests
Schema | dev-docs/framework/platform/database-migrations.md | FluentMigrator, module-owned tables; non-destructive down | Fresh/repeated migration on SQL Server
Scheduler | BonakMarket.ERP/Tasks/ErpSynchronizationTask.cs | Native ITask/ITaskStore available; evaluate cadence versus worker requirements in phase 3 | Scheduler/worker lifecycle tests
Duplicate keys | BaseEntity and EF mappings | Unique message and per-consumer keys | Concurrent duplicate delivery tests

Code search did not return results for existing inbox/outbox; full repository
enumeration and overlapping implementation discovery remain unverified. Review
before integrating producers. Validation unit tests have been authored in BonakMarket.Core.Tests. Build, SQL migrations and tests have not run in
the editing environment. No existing ERP, identity, storefront or core code is changed.

## Remaining phases
2. Local atomic fan-out, registered typed handlers, durable receipt and message version resolution.
3. Atomic claims, fenced leases, crash recovery, retry and dead letters, safe ordering and shutdown.
4. Native admin settings, permissions, history, dashboard and controls.
5. Retention and redaction, production SQL Server and BDD tests.
6. ERP integration and reconciliation with verified idempotency.
7. Optional external transport.
