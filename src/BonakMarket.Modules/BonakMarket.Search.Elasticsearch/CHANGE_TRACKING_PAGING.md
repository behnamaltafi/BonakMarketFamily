# Resumable CT window — implementation audit

**Current handoff:** [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md) and
[FINALIZATION_AUDIT.md](FINALIZATION_AUDIT.md) supersede earlier checkpoint status,
page limits, every-window sweep and unregistered-selector statements below.
The following historical design/checkpoint notes are retained for context.

Approved continuation of the provider-owned capture metadata. No changes to
the five native tables, Core, ERP, Messaging, Storefront or existing contracts.
No build, tests, migration or database operation executed.

| Requirement | Native/current source | Reuse decision / reason | Verification |
|---|---|---|---|
| Bounded capture | CaptureSourceReader.ReadChangesAsync, CaptureCoordinator | Extend existing snapshot CT reader with fixed upper version and keyset order (version, row ID); no second queue | >500 rows, same transaction version, exact page size, empty tables |
| Durable progress | SearchCaptureCheckpoint, SourceCapture migration, rowversion | Add four provider-only columns via additive FluentMigrator; checkpoint still advances only after all five sources | Crash before/after commit, concurrent attempts, old migration upgrade |
| Source/owner consistency | CaptureReferenceReader, SearchWorkStore.MarkDirtyAsync | Reuse current native projection/old-owner mapping and atomic dirty work | Reparent, deletes, row changed beyond upper boundary, later capture |
| Scheduler | SearchIndexBuildTask, native ITask | Up to four sequential pages in existing cooperative 30-second capture slot; fresh scopes | Cancellation, timeout, idle/fault stop, baseline progress |
| Publication | CaptureCoverageGate, SearchPublicationStore, ActiveGenerationReadiness | Reject open or inconsistent cursors; require later full sweep and drained queues | Partial page, stale version, retention loss, coalesced transient row |

Microsoft documents that CHANGETABLE returns coalesced changes, not a row
history, and recommends snapshot isolation for enumeration:
https://learn.microsoft.com/en-us/sql/relational-databases/system-functions/changetable-transact-sql
https://learn.microsoft.com/en-us/sql/relational-databases/track-changes/work-with-change-tracking-sql-server

A fixed lower checkpoint L, fixed upper U and source-local cursor are durable.
Each page validates retention against L, not the cursor; reads latest changes
with L < version <= U and lexicographic position greater than the cursor.
A change coalesced to version > U will be captured from U in a later window.
No later row is claimed as a historical image. A cursor advances only with
the owner and dirty work commit. Exhaustion of all five sources commits U.
A full page always requires another read (including the exact-size case).
The window blocks customer readiness and alias dispatch regardless of queue
emptiness. Rowversion and unique keys fence concurrent writes.

A paged window can omit transient inserted/deleted keys (including Product)
that an independent worker saw. Conservatively require a new full sweep after
EVERY completed window, even if it was empty or product-only. This is a
deliberate availability tradeoff: continuous CT changes can keep SQL fallback
active. Do not equate window completion with historical completeness or
production readiness. A future optimization needs proven write/read fencing.

The legacy source_window_overflow fault occurred before any owner or
checkpoint updates; retry only that code with the unchanged epoch and valid
signature/retention. Other faults remain terminal. Do not manually move
versions, clear open windows, reuse epochs, or downgrade to an older binary.
All hosts must be fenced and upgraded together before the additive migration.
Quiet initial owner bootstrap and retention requirements remain unchanged.

Limits: 500 changed rows per page, four pages per tick (up to 2,000 rows,
not necessarily unique products), same 30-second cooperative slot. Empty
source pages consume a slot. The database still may scan/sort CT history;
benchmark plans, retention, backlog and availability. No runtime tests run.

## Executable state regression tests

The separate provider-owned test project
`test/BonakMarket.Search.Elasticsearch.Tests` references the actual module,
uses the repository's existing NUnit versions/common props and tests the
real internal CaptureWindow state transitions (friend assembly only). It
does not change existing native test projects, solution, CI or production
HTTP contracts. Run locally:

```bash
dotnet test test/BonakMarket.Search.Elasticsearch.Tests/BonakMarket.Search.Elasticsearch.Tests.csproj
```

State tests cover additive upgrade, fixed bounds, same-version continuation,
all five table transitions, invalid cursor, monotonicity and next window.
They do not prove SQL CT semantics, snapshot consistency, rowversion conflict
handling, owner mapping, dirty acknowledgement, or provider integration.
No build or tests executed by the author. Full sweep remains mandatory for
every closed window; the owner map records last observed eligible owners,
not a historical row image at the upper version.
