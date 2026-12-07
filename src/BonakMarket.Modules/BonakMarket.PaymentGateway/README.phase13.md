# Phase 13: Zarinpal v4 and unified reconciliation

## Native reuse audit (target 7bc9032)

| Requirement | Native source | Decision | Verification |
| --- | --- | --- | --- |
| Credential scope | MerchantCredentialStore, ZarinpalConfigurationService, PNA resolver | Exact original version, encrypted native setting; no new credential store | Existing credential tests and resolver integration |
| Wire transport | PardakhtNovinClient, BehpardakhtClient, PaymentAttempt | Bounded fixed-origin v4 JSON, no redirects/logging/retry; exact persisted IRR amount, typed observation, no card storage | Fake HTTP tests |
| Callback | PardakhtNovinCallbackInput, BehpardakhtCallbackInput | Common duplicate-field rejection, exact authority and status correlation; no public endpoint | Parser and mismatch tests |
| Reconciliation | PaymentReconciliationQueries, PaymentReconciliationTask, existing native admin grid | Extend existing query and monitoring to all three providers, optional filter; no automatic recovery or release | SQL scope and read-only tests |
| Checkout and settlement | CheckoutPlacementEvidenceStore, native PaymentMethodBase, PNA coordinator, native settlement/outbox | Keep disabled until verified contract and real SQL/native integration tests; no new public route or financial state change | Activation gates remain open |

Zarinpal v4 request and verify examples:
https://github.com/ZarinPal-Lab/RestrictContentPro/blob/master/RCP_ZarinPal.php
and https://www.zarinpal.com/pg/StartPay/ (public examples, not a merchant-specific
contract). Request uses a whole rial amount and explicit IRR; verify sends the same
amount and stored authority. Codes 100 and 101 with a valid positive reference are
observations only; no verified amount is invented. Confirm endpoint, code semantics,
token format and amount binding with the PSP before activation. All errors, including
NOK, remain uncertain; no automatic retry or reservation release.
The typed client is registered but not wired to public checkout. Resource refresh is
needed for existing installations. Build, SQL and PSP tests are not executed here.
