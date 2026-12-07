# Phase 15: Shared native settlement and internal integration

## Native reuse audit (target 91cbdd7)

| Requirement | Source | Decision | Verification |
| --- | --- | --- | --- |
| Provider dispatch | Shared coordinator, existing provider-specific callback parsers and native settings | Register typed coordinators and one internal dispatcher; no service locator outside DI composition | Existing PNA SQL tests and new multi-provider scenarios |
| Apply verified payment | PNA settlement policy/service, native IOrderProcessingService.MarkOrderAsPaidAsync | Extract one common SQL transaction; verify provider, original order/customer/store, base currency, amount, reference and unique application; PNA facade retains compatibility | PNA rollback and conflict tests; Zarinpal/Behpardakht synthetic evidence tests |
| Durable downstream fact | PaymentAppliedOutbox and existing IOutboxPublisher | Same deterministic event, same outer transaction, no duplicate OrderPaidEvent | SQL tests |
| Production activation | PaymentGatewayAvailabilityFilter, provider hard blocks, StorefrontPaymentsController | No widening of checkout eligibility, no public bank callback, no promotion of provisional observations to verified money | Activation remains blocked pending actual PSP and native transaction tests |

The common native settlement service is deliberately unregistered and is not
called by the observation coordinator. It only accepts independently established
verified evidence. Zarinpal requires a positive numeric reference; Behpardakht
also requires the final reference to match the durable callback candidate.
No bank response is interpreted as final proof until the merchant-specific
contract is confirmed. No new schema beyond phase 14, no native order, Core,
StorefrontApi, OData, other modules, or CI modifications.

Remaining activation gates:
1. Obtain actual merchant documentation and validate bank request, callback,
   final verification/settlement, inquiry, reversal, and retry semantics.
2. Finalize provider-specific authenticated evidence and reconciliation
   recovery rules; do not release an unresolved reservation based on a timeout.
3. Audit final primary-currency binding and native online order placement
   eligibility; coordinate changes with StorefrontApi and native payment writers.
4. Connect guarded start and callback endpoints with HTTPS, strict transport,
   trusted store and return origins; add a browser POST handoff for Behpardakht.
5. Execute build, fresh/migrated SQL, native side-effect/concurrency, admin Razor
   and approved sandbox tests before removing the native hard blocks.

No live bank request was made. Build and tests are not executed in this environment.
