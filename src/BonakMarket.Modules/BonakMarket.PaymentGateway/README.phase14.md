# Phase 14: Shared durable payment lifecycle

## Native reuse audit (target c68d5cc)

| Requirement | Source | Decision | Verification |
| --- | --- | --- | --- |
| Trusted payment snapshot | CheckoutPlacementEvidenceStore; PardakhtNovinPlacementResolver and AttemptPolicy | Extract common scope, original order identity, selected method, accepted total and IRR checks; PNA facade retains existing behavior | Existing PNA placement/policy tests; provider mismatch tests |
| Reservation/claim | PardakhtNovinPaymentCoordinator, PaymentAttempt and filtered unique indexes | Extract the existing serializable SQL workflow into one generic coordinator; thin typed wire adapters only | Existing PNA SQL tests execute through shared coordinator; Behpardakht SQL scenario |
| Handoff | PNA and Zarinpal GET, Behpardakht form POST | Typed internal handoff result, only after committed authority; no replay redirect, no public endpoint | Fake bank and SQL test |
| Callback | Existing PNA claim, Zarinpal and Behpardakht parsers | One durable confirmation claim, exact correlated provider fields; nullable candidate reference persisted before network, never bank evidence | Fresh/migrated SQL, duplicate and changed candidate tests |
| Reconciliation | PaymentReconciliationQueries/Task | Keep unresolved and provisional successes reserved; no automatic retry/release | Existing tests, all-provider review filter |
| Settlement | PNA settlement service / native order and outbox | Still isolated pending authoritative PSP proof and native side-effect/concurrency tests | No live or public settlement |

The shared coordinator is not wired to public payment or callback routes.
Provider-specific adapters call the fixed wire clients; bank codes remain
observations only. PNA, Zarinpal and Behpardakht use one lifecycle and the
same order reservation, not parallel tables or independent retry logic.
Behpardakht currently observes the combined verify/settle contract only.
Before any bank call the untrusted SaleReferenceId candidate is persisted
in the existing PaymentAttempt table, and it cannot change on replay.
Do not infer the bank reference or amount from this candidate.
Forward-only guarded migration adds a nullable column; no backfill or default
value invents evidence. Update existing installation before runtime use.
Fresh and migrated SQL fixtures cover the new migration and lifecycle.
No Core, StorefrontApi, OData, other modules or CI changes.
Build and tests remain unexecuted; hard activation blocks remain in place.
