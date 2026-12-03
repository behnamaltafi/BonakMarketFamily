# Purchase customer preparation — phase 6 (ERP only)

## Scope
No checkout, login, registration, JWT, Identity, Core, messaging, scheduler,
public API or admin actions are changed. No new database table, migration,
settings, or DI service. The existing scoped ErpCustomerMappingService is the
single owner of the customer mapping lifecycle and durable create intent.

## Trusted server entry point

```csharp
var result = await mappings.PrepareForPurchaseAsync(
    customerId,
    companyCode,
    expectedSource,
    creationRequest, // null: check/revalidate only; non-null: explicit create if absent
    cancellationToken);
```

Customer ID must come from the authenticated, authorized native context.
Company and expected source must come from the server-resolved order/ERP
routing configuration, not from mobile input. This is not a public API.
The existing independent-unit-of-work guard rejects active EF/ambient
transactions and unrelated tracked changes. Use a separate clean DI scope.

## Outcomes

| Status | Meaning |
|---|---|
| Linked | Existing relationship freshly verified, or newly created and confirmed by read-back. Link contains customer/mapping ID, company, source, ERP ID/code, revision and verification UTC. |
| CreationDataRequired | No match in the supported source/lookup formats and no creation request, or invalid creation data. No ERP write was submitted. |
| ProfileRequired | Native profile incomplete, invalid/missing national code, or verified phone missing. |
| ReviewRequired | Existing candidate, identity/code disagreement, pending/uncertain creation, rejected write or reconciliation required. No automatic replay. |
| ConfigurationRequired | Route/source mismatch, unavailable profile bridge, disabled provider writes, or other known configuration errors. |
| Busy | Company lock contention, local identity changed or stale mapping revision before a write. Revalidate before a new explicit call. |
| Unavailable | Known transient failure before durable write intent; not evidence of absence. |
| Blocked | Other known integration failures; fail closed. |

Only Linked includes an ERP identity; do not return the result directly to
a public client. ErrorCode is internal operational metadata. Unexpected
exceptions and cancellation propagate, as does misuse of a non-independent
unit of work. All failures block use of the ERP customer relationship.
No automatic retry or order is started by this method. The method persists
mapping state even if creationRequest is null; it does not write to ERP.

## Creation and revalidation rules

- An enabled Customers route, stable expected source, existing company SQL
  lock, native registered customer eligibility and verified phone are required.
  Reuse native NationalCodeValidator; a structurally valid national code is
  not proof of identity.
- Recheck both identity keys and the external code before returning a linked
  relationship. Existing candidates require the same human-reviewed mapping
  policy as phase 3. No automatic link from the mobile or national code.
- A non-null ErpCustomerWriteRequest explicitly permits creation only after
  successful no-match lookup. Provider EnableCustomerWrites must be enabled.
  No default customer master data is invented. The caller supplies reviewed
  store/type/registration/category/activity/level/city/address fields from
  authorized native data and ERP configuration. Stable reference, name,
  mobile and national code are derived inside the mapping service.
- Preserve the existing durable PendingCreation + ErpSyncRun workflow and
  single POST. Verify returned ID and code across the exact-ID and both
  identity lookups. A transient read-back or persistence failure after durable
  intent is reported as uncertain, not as ordinary preflight unavailability.
  Repeated explicit calls cannot replay a pending/uncertain write; reconcile
  through the existing admin workflow first.
- Successful repeated preparations reuse the mapping without a new POST.
  Recheck both current lookup codes; if they agree, refresh the stored ERP code
  (the ERP ID is unchanged). Disagreement requires review. No ERP update.
- No new claim of upstream ReferenceCode idempotency, external-writer
  isolation, or absence across branches and unsupported storage formats.

## Future checkout integration boundary

Resolve the company/source required by the order and validate the native
checkout draft, authenticated customer, addresses and profile first. Invoke
this service only at an explicitly authorized server step, in an independent
scope before the native order transaction. Revalidate checkout and ERP
relationship freshness before final submission. Keep the existing checkout
idempotency key and PlaceOrder flow authoritative. The result is a snapshot,
not a reservation, authorization token or commercial eligibility decision.

A confirmed ERP customer may remain even if the later local order fails.
Do not attempt compensating ERP deletes or silently switch source on retries.
A pending creation must be reconciled before changing the source. Multi-company
order routing, commercial customer status/credit policy, availability, prices,
stock, order submission, payment, checkout error mapping and actual integration
are out of scope. Do not equate Linked with permission to purchase.

## Native reuse and verification

Read AGENTS.md, data-access, security and native-reuse guides. Reviewed
StorefrontApi CheckoutSessionsController, CheckoutAddressChecks, CheckoutAttempt,
native NationalCodeValidator and IStorefrontSmsProfileService; these remain
unchanged. Reuse ErpCustomerMappingService, provider, ErpOperationRouter,
ErpOperationLock, ErpSyncRun and existing write opt-in. The result contract is
a narrow adapter for future checkout, not a second customer lifecycle.

Extend existing ERP SQL workflow fixtures (fresh and migrated schema) with
no-write preparation, wrong source, unreviewed candidate, fresh linked code,
single create and authoritative identity, preflight vs post-intent failure,
invalid national code, independent transaction guard, inconsistent codes and
disabled writes. Tests use synthetic data and fake ERP only.
Run the instructions in README.customer-tests.md. Build, SQL fixtures, actual
coverage, real Varanegar write contract and commercial status are not verified
in the editing environment. PR remains draft until those gates are satisfied.
