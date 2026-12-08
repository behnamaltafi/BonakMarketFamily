# ERP sales writes — explicit standalone commands

All external commands are disabled by default. Configure a company-routed Orders, Receipts, Settlements or Distributions operation and verify the actual deployed API before enabling the relevant provider JSON flags:

```json
{
  "EnableOrderWrites": false,
  "EnableReceiptWrites": false,
  "EnableDistributionWrites": false,
  "EnableSalesReportPosts": false,
  "SalesCurrencyCode": null
}
```

The currency is intentionally separate from catalog PriceCurrencyCode; supply IRR or IRT only after independent verification. Caller supplies already-converted ERP amounts; the provider never guesses or converts them. Quantities are in the smallest ERP unit. Gregorian DateOnly values for orders, receipts and settlement are converted to ten-character Persian dates. DistributionSave has a candidate ISO date/body based on its documented date type. The document has no complete JSON wire examples for the write/report endpoints. Array versus object, optional nulls, response envelopes, field names, monetary unit, and distribution date format must be confirmed on an isolated ERP. All writes use the existing HTTPS allowlist and one-shot POST transport, including no replay on 401/timeout.

## Trusted application commands

Resolve company and expected source from authorized server context; never use caller-supplied tenant/source. Invoke ErpSalesWriteService in a fresh DI scope outside a local order or payment transaction, after verifying the native order, linked ERP customer, item mapping, quantities, prices and payment. Do not call provider preparation delegates directly.

| Service | ERP endpoint | Scope |
|---|---|---|
| CreateOrderAsync(withInvoice=false) | CreateOrder?ActionType=1 | Request only |
| CreateOrderAsync(withInvoice=true) | CreateOrder?ActionType=5 | Request plus special invoice |
| PreviewOrderAsync | PreviewOrder | Read-only POST, no journal |
| CancelOrderAsync | CancelOrder | Exactly one OrderRef or ReferenceKey |
| CreateReceiptAsync | CreateReceiptSettelment | Deposit receipt and settlement |
| SettleInvoiceAsync | SaleSettelmentSave | Existing receipt, not a second settlement of a newly created receipt |
| CreateDistributionAsync | DistributionSave | Explicit one invoice/voucher |
| GetDistributionExitFormAsync | DistributionExitForm | Report only |
| CreateStockExitAsync | ExitVocher | Explicit approved stock exit |

The source PDF describes free-invoice actions 6–9 in its inconsistent revision history, but no verified lifecycle contract is available; these are not enabled.

## Durable intent and uncertain results

Reuse ErpSyncRun and the company SQL application lock. The stable order ReferenceKey is the creation correlation ID. Supply a different stable correlation GUID for every distinct cancellation, payment, settlement or logistics command; reuse it for ambiguous retries, never generate a new ID to bypass the journal. Under the company lock, resolve and revalidate route revision, connection configuration/version and source. Prepare/validate the body first, then persist a Pending run before the external call. A previously attempted correlation/action in the company blocks replay even after a source rotation. All failures after intent are conservative ReviewRequired; if DB cleanup fails, Pending remains and is also non-replayable. No HTTP call is inside an EF or ambient transaction. No new schema or dependency.

ReportedSuccess means that the ERP returned only informational results and, for order/receipt, valid document IDs/numbers/types. It is not authoritative read-back. Warnings, mixed results, partial/malformed responses, transport failures and post-submit DB failures require reconciliation. Multiple document identities are returned to the trusted caller for split orders, but the existing run table stores only counts/status, NOT the external IDs or immutable payload fingerprint. Caller must persist returned identities in its own approved mapping before enabling an automatic workflow. The journal is an intentionally conservative attempt guard, not a guarantee of upstream idempotency, external-writer isolation or crash-proof unique correlation across lock/session loss. It provides no automatic requeue/unblock and does not resolve uncertain outcomes. GetStatusAsync returns metadata for a known company, operation and correlation; pending requires manual investigation. No raw ERP messages/payloads, credentials or customer data stored.

No checkout, native order/payment status, login, storefront contract, public endpoint or messaging consumer changed. Existing Messaging local handlers explicitly prohibit nontransactional HTTP side effects; safe automatic integration requires a separately approved durable external-effect workflow and identity reconciliation. Do not enable a write using live business records merely for testing.

## Native reuse audit

| Requirement | Existing source | Decision | Verification |
|---|---|---|---|
| Transport | Infrastructure/ErpHttpClient.cs, ErpEndpointPolicy.cs, ErpHttpTransport.cs | Reuse PostOnceAsync; optional outcome code preserves customer behavior | disabled flags, request paths, 401 no replay |
| Routing | Services/ErpOperationRouter.cs, ErpProviderResolver.cs, Infrastructure/ErpOperationLock.cs | Reuse company route and lock, source and version check | route/source changes, lock contention |
| Durable attempt | Domain/ErpSyncRun.cs and customer mapping workflow | Extend use of existing history without schema; no claim of external idempotence | SQL duplicate intent, concurrent and restart tests required |
| Amounts | Existing VaranegarPriceCurrency and native checkout ownership | Explicit source currency, no recomputation; don't apply amounts to local native records | invalid currency, smallest unit, Persian dates |
| External events | BonakMarket.Messaging/README.md | Preserve local-only handler contract; no external HTTP in inbox | future external-effect contract |
| ERP command contracts | Varanegar PDF sections 9–11, 21, 31–34 | Candidate standalone adapters, opt-in and fail closed | disposable ERP fixtures and read-back |

Build and targeted provider tests are mandatory before merge. No tests or actual ERP requests were executed in the editing environment. SQL Server journal tests, explicit operator reconciliation, external identity mapping, source currency verification and live stock/order reconciliation remain open merge gates for automated production use. See README.catalog-application.md for restricted scheduled catalog application.
