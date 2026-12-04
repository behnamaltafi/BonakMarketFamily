# Order details and payment status

All routes require the current authenticated customer/store scope.
GET /api/storefront/v1/orders retains its paged response and adds status objects, item counts,
stored customer currency/rate, paid date and up to four current product previews.
GET /orders/{id} retains order and items, adds stored financial amounts, order address snapshots,
shipment summaries, selected methods, comment and action capabilities. SKU and attribute description are
historical fields; currentProductName/currentImageUrl are explicitly live catalog metadata, nullable when
not visible. Render attributeDescriptionHtml in a sanitized renderer. No sensitive payment credentials,
authorization references or internal order notes are returned.

Amounts are returned in the historical CustomerCurrencyCode, using the stored CurrencyRate. CurrencyRate
is informational only; do not convert the returned amounts again. Stored database amounts are unchanged.
Financials are a breakdown, not a client recomputation instruction. Status codes are stable; titles are
English fallback labels for client localization.

GET /orders/{id}/payment-status reads native order state. Authorized is not paid. Refund and void are
distinct. IsPaid means current native status is exactly Paid. PaidDateUtc records historical payment.
This endpoint does not contact or verify the provider and never changes state. Poll only while awaiting
a provider outcome; existing browser retry action remains native browser-only. Direct API invoice and
self-service cancellation are not advertised. BrowserInvoiceUrl requires native cookie login.

## Remaining native confirmation/payment integration
Checkout draft is not submitted by these changes. Core PlaceOrderAsync creates a DB transaction but calls
ProcessPayment before persisting the order. OrderGuid has a nonunique index. Native workflow consumes MVC
form/session payment information. A GUID alone is not a durable idempotency guarantee. Before adding confirm,
implement a durable per-attempt record/unique constraint, expected total verification immediately before
provider processing, and provider-specific idempotency/reconciliation for uncertain outcomes. Review each
supported provider's callback/redirect and form/confirmation requirements. Do not expose an unrestricted
payment retry or client-supplied paid status. Native PDF helper is in BonakMarket.Web, not a module service.
No Core, OData, Web, package or migration changes in this commit. Contract/Swagger tests added but not run.

## Historical display currency

Order totals, lines, financial breakdown and payment status use their ordinary monetary fields
in the currency at purchase time. Missing historical currency metadata yields null amounts.
A historical USD order remains USD. No nested display object and no conversion by the client.
The native browser/PDF invoice retains its existing presentation and cash-rounding rules.
Return requests remain quantity-only; refunded amounts come from order financials and payment status.
Reward history linked to an owned order uses its historical currency; unlinked entries use the
working currency, based on the native primary amount. Each history entry includes currencyCode.
