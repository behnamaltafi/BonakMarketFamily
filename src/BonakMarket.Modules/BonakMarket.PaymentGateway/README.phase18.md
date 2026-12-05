# Phase 18 — payment start, browser handoff and callback

## Native reuse audit (target 6197733)

| Requirement | Native source | Decision | Verification |
| --- | --- | --- | --- |
| Owned post-placement start | StorefrontPaymentsController, StorefrontAuthorizationFilter, StorefrontPaymentQueries, CheckoutPlacementEvidenceStore | Same JWT, order/customer/store and permissions; key header only, accepted original quote; isolated scope and shared coordinator | API contract and SQL lifecycle tests |
| Browser handoff | OnlinePaymentHandoff, PNA/Zarinpal GET, Behpardakht fixed form POST | Add optional Handoff DTO only for initial committed request; preserve RedirectUrl for GET; validate fixed origins and token format; never replay token | Serialization and handoff projection tests |
| Callback | OnlinePaymentLifecycle, provider-specific parsers, native Store.GetBaseUri | Anonymous provider-specific routes; HTTPS, exact native store origin and path, bounded one transport, durable correlation | Route metadata, origin and callback tests |
| Result | Existing native order payment status and read-only payment attempt DTO | Fixed 303 to same-origin neutral result page; client polls owned API, never marks Paid from callback | Callback/response tests |
| Release | OnlineCheckoutPolicy | All PSPs remain source-level blocked; app switch cannot bypass; callbacks of future released PSPs independent of operator start switch | Disabled-gate tests |

### Frontend sequence (when a provider is released)

1. Select the native provider, prepare/review/confirm the checkout using the
   existing session endpoints. Confirmation returns a committed OrderId and
   native Pending payment state; it does not initiate a bank transaction.
2. POST /api/storefront/v1/orders/{orderId}/payments with JWT and a new UUID
   Idempotency-Key header. No body, amount, callback URL or provider input.
3. On the first committed AwaitingPayment response, open Handoff.Url using
   Handoff.Method. GET providers also return RedirectUrl. For Behpardakht,
   render/submit an HTML form with method POST, action Handoff.Url, and hidden
   inputs from Handoff.FormFields (RefId). Do not append RefId to a URL or
   collect card data. Treat these values as short-lived payment handoff data;
   do not log or persist them. Use the user's payment browser.
4. The PSP returns to the fixed provider-specific callback. Zarinpal uses GET
   query, Behpardakht POST form, and PNA provisional POST form. Verify the
   PNA transport and all merchant-specific contracts in phase 16 before release.
   Public discovery examples: Zarinpal v4 GitHub ZarinPal-docs-php and
   Behpardakht mavinoo/BankMellat. These are not authoritative merchant contracts.
5. The callback validates origin and correlation and stores a provisional
   server observation; it redirects to /payments/result with no query/body
   echo. Close the payment browser and return to the application. No arbitrary
   client-supplied return URLs or app deep links are accepted.
6. Read GET /api/storefront/v1/payments/{paymentId}, or GET
   /api/storefront/v1/orders/{orderId}/payments and native order payment-status.
   Only IsOrderPaid / native Paid authorizes fulfillment. A bank return is not
   success. For 503 after initiation, poll or retry the identical key. Do not
   issue a new key to bypass a reservation. The same key returns the persisted
   payment without replaying handoff data. A Created intent can resume its
   unclaimed start; an Initiating/Unknown intent requires reconciliation.

While the release gate is closed, no new online checkout is eligible,
no new bank start is sent, and public callbacks return 503. Existing owned
payment history remains readable. The result message uses native localization
resources and is plain text; no browser storefront or external app redirect is required. No automatic release, retry, reversal,
refund or settlement from provisional evidence is introduced.

Deployment prerequisites: trusted proxy forwarded scheme/host and host
filter configuration, correct HTTPS Store.Url/path base, no request body,
query or Location logging for payment routes (including reverse proxy/APM),
resource refresh where needed, integration tests through the native host,
and merchant-specific evidence and settlement activation. Route, handoff,
origin, optional DTO serialization and closed-gate tests are authored but not executed. No live PSP request
or build/test execution was performed in this environment.
