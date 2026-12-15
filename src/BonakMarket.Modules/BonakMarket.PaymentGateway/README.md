# Payment Gateway

Three native providers: Pardakht Novin Arian, Zarinpal and Behpardakht Mellat.
**Not verified for live payments.** Native payment activation and store-scoped
credentials control provider eligibility. There are no separate Storefront activation
switches. Leave unverified providers inactive in the native admin until merchant
contract, final confirmation and native settlement integration are verified.
No live PSP calls or confirmed financial results were tested.

## Architecture

- Native PaymentMethodBase, IPaymentService and provider configuration own
  activation, display order, permissions and native order placement.
- OnlinePaymentProviderBase returns Pending only for a trusted, authenticated
  Storefront checkout quote. It never calls a bank inside order placement.
- OnlinePaymentPlacementResolver resolves an already committed order against
  original accepted quote evidence; client amounts/currencies are never charged.
- OnlinePaymentCoordinator owns one durable reservation, initiation and
  confirmation lifecycle. PaymentAttempt keeps separate bank and application
  statuses. SQL persistence of each claimed revision is checked before bank I/O.
- OnlinePaymentAdapters and typed PSP clients own wire protocol differences.
  MerchantCredentialStore owns store/account/version-bound protected native
  settings, with one credential resolution path.
- OnlinePaymentSettlementService applies independently verified evidence using
  the native order service and existing Messaging outbox in one transaction.
  A correlated callback with newly persisted or previously verified evidence invokes this
  service. Zarinpal v4 binds the exact persisted amount through Verify (100/101 with
  reference). PNA requires status 0, matching token/RRN and an explicitly echoed exact
  amount; absent amount or code 2 stays provisional on the initial confirmation path. The guarded
  read-only inquiry recovery path additionally accepts code 2 with exact correlated token,
  amount and RRN. Mellat only promotes authenticated
  VerifySettle success (0/45), or explicit Settle success (0/45) following code 43,
  under a version-bound, explicitly confirmed standard full-amount terminal contract.
  The browser amount is never evidence; conflicting FinalAmount is rejected. Existing
  credentials default to unconfirmed. No live release is authorized.

## Admin

Use /Admin/PaymentGatewayAdmin/Index. The store-scoped native admin pages share
navigation: Overview, Settings, Transactions, Reconciliation. Configuration
uses native StoreScope and provider activation; no duplicate activation
switch, fee logic, settings table or automatic failover. Configuration
readiness is local only, not a connection test. Transaction history provides
bounded native DataGrid search by provider, order, payment ID, status and
creation range (UTC). Details link to the native order and show a read-only
timeline, verified reference only, no authority or merchant secrets. History
and reconciliation require native order read permission in addition to
payment configuration read permission. Legacy PNA GET bookmarks redirect;
the duplicate legacy write/data endpoints are removed.

PNA details offer a read-only bank inquiry using the stored merchant and token.
The request and relevant response fields are corroborated by the public implementation
of I.P.IT.012.00, not an authenticated merchant contract. The admin inquiry never changes
order/reservation. The separate opt-in recovery job requires code 2, exact token,
amount and RRN, and a previous durable confirmation claim before applying native settlement.

Mellat refund administration is available from the payment details page.
The new PaymentRefund table stores one active reserved intent per original
payment. The operator creates a whole-rial draft, optionally cancels it
before submission, or explicitly submits it once using its durable request ID.
Submission is gated by a separate version-bound refund contract flag (off
for all existing credentials). Code 0 with tracking is Pending, never
completed. Unknown or pending holds the reservation indefinitely; there is
no automatic retry. A different authorized operator may apply a final result
from an independently verified official bank report, including request ID,
amount and tracking/evidence reference. This is manual reconciliation, not
an implemented bank refund inquiry. Native order refund bookkeeping runs in
the same transaction as the ledger's completed transition and refuses any
order/amount divergence. Native core refund actions now consult the module guard;
a reserved or already applied refund blocks the native path. Managed offline actions
use SQL Server serializable isolation and fresh identity/amount checks. The workflow
uses a dedicated confirmed external refund bookkeeping path inside its ledger transaction.
Direct database or external PSP refunds bypassing the application remain operational risks.
Native synchronous refund flags remain false. PNA and Mellat reversal remain wire-only
until their durable lifecycle and finality rules are verified.

## Customer API (after end-to-end verification)

1. Complete native Storefront checkout prepare, review and confirm. Use the
   accepted base IRR amount, cart fingerprint and idempotency key.
2. POST /api/storefront/v1/orders/{orderId}/payments with JWT and UUID
   Idempotency-Key; no request body. Only the initial committed start
   returns Handoff. GET providers preserve RedirectUrl. Mellat requires
   POST Handoff.Url with exact FormFields.RefId, never a query parameter.
3. The PSP returns to its fixed HTTPS callback:
   - POST /payments/callback/pardakhtnovin/{paymentId}
   - GET /payments/callback/zarinpal/{paymentId}
   - POST /payments/callback/behpardakht/{paymentId}
4. A valid return redirects to /payments/result, a neutral localized page.
   Correlated unsuccessful Zarinpal/Mellat returns never release, mark
   failed or otherwise mutate payment state, or call the PSP. A later
   valid positive callback can still be processed.
5. Poll owned GET /api/storefront/v1/payments/{paymentId} or
   GET /api/storefront/v1/orders/{orderId}/payments and native order
   payment-status. Only native Paid establishes order payment.
   Repeating the identical start key is safe for status recovery; no
   bank call or handoff replay for an already initiated attempt.

### Remaining release blockers

- Obtain actual merchant documentation and test environments: exact
  request/verify/settle, callback transport, identity/amount binding,
  recovery/inquiry, reversal and response finality. No guessed finality.
- Lost initial handoff: read/recover the same durable attempt; do not
  recreate or replay the handoff until the PSP's token reuse and
  transaction-query rules are verified.
- Credential rotation after payment history: currently intentionally
  blocked. Design version retention and account identity verification
  with the merchant contract; never overwrite credentials needed by
  outstanding attempts or infer that a new merchant is the same account.
- Native admin cancellation/edit/manual-payment and other concurrent
  writers must be tested with outstanding online reservations before
  enabling online checkout. Native settlement side effects and outbox consumers
  require integration tests.
- Validate native host Razor rendering, RTL, trusted proxy HTTPS/host,
  logging redaction, fresh/migrated SQL, and each bank's test environment.

## Native Reuse Audit — refactoring phases 20–24

| Requirement | Native source | Decision | Verification |
| --- | --- | --- | --- |
| Common administration | Messaging/Views/MessagingAdmin/_Navigation.cshtml, Index.cshtml, Queue.cshtml; MultiSms/Views/MultiSms/Configure.cshtml; ERP/Views/Shared/_ErpNavigation.cshtml | Reuse shared admin layout, native Bootstrap navigation, StoreScope, DataGrid search, localized labels and permissions. One controller, menu item and selected store. | PaymentAdminContractTests; host RTL smoke pending |
| Transaction read | PaymentAttempt, existing PaymentHistoryQueries and PaymentReconciliationQueries; MessagingAdmin/QueueData | Extend SQL projections, fixed ordering, explicit filters and scoped details; no additional schema. | SQL history filter and cross-store detail cases |
| Credential resolution | MerchantCredentialStore, native SettingFactory, DataProtection | Consolidate protected exact-version read/decryption; preserve history freeze and single-store constraint. | Existing credential and fake-bank SQL tests |
| Lifecycle | OnlinePaymentCoordinator, native Order and Messaging Outbox | Remove PNA compatibility wrappers; direct shared workflow tests and durable revision verification. No additional event bus or repository. | Existing SQL fixtures, callback and settlement tests |
| Bank return | Existing provider callback parsers and coordinator | Correlated negative browser return is neutral, no claim or PSP I/O; mismatched identity remains rejected. | SQL negative then positive return cases |

No Core, StorefrontApi, database migration, CI or external package change was
made during this refactoring. Historical phase notes remain available for
traceability, not as current operational instructions:
[13](README.phase13.md), [14](README.phase14.md), [15](README.phase15.md),
[17](README.phase17.md), [18](README.phase18.md). Earlier phase notes are
preserved in the repository history at dcb8e59b8ac2ff531bd991eaefa1261c8a80e455.

## Recovery schedule

The existing monitoring job remains read-only for financial records and registers `Verified payment recovery` on older installations. The new native scheduled task is disabled by default; enable it only after staging validation of native paid-event consumers and credentials. It scans outstanding verified attempts and applies the native settlement, or for Zarinpal uses the documented read-only Inquiry status followed by original-amount Verify. A previously claimed confirmation is only reverified after an authenticated VERIFIED response, and only 101 with a valid reference may recover it. Neither inquiry status nor age releases reservations. Mellat uses read-only Inquiry after an existing confirmation claim and promotes only explicit already-settled code 45 with a confirmed standard terminal contract. Inquiry 0/43 is not settlement proof. PNA inquiry recovers an already claimed confirmation only for code 2 and exact authenticated token/amount/RRN. Other unresolved responses stay in reconciliation. No automatic reverse or refund is authorized.

## Validation

From the repository root, with the .NET 10 SDK:

```bash
dotnet build BonakMarket.sln -c Release
dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj -c Release --filter "FullyQualifiedName~Checkout.Payment"
```

Set BONAK_PAYMENT_TEST_SQLSERVER only to an isolated local SQL Server
connection string: fixtures create/drop uniquely named test databases and
use fake PSP responses. Refresh module localization after installation.
Source review and commit verification were performed; SDK, Razor host,
SQL and real merchant tests were not run in the editing environment.
