# Custom module integration fixes

Follow-up to PR #53, based on 1be368cffeff0c1703f9170245d942d2fb94cc09. Scope explicitly approved: seven integration findings. Keep refactor branch unchanged; no schema migration, API input/output shape changes, CI modifications, database writes or provider calls. No build/test execution per user direction.

## Phase 1 — OData permission and messaging monitor

Native reuse audit (read AGENTS.md, security.md, native-reuse-audit.md and Messaging README):
| Requirement | Native source | Decision and gap | Verification |
| --- | --- | --- | --- |
| Language PATCH authorization | WebApi/Controllers/Localization/LanguagesController.cs; native Permission attribute; PUT already uses Configuration.Language.Update | Correct copied Category.Update permission; no route/body changes | Review native ACL with language-only and category-only roles in staging. |
| Count truly claimable messages | Messaging/Tasks/MessagingWorker.cs, ProcessingOptions.From, MessageClaimStore and QueueQueries; MessagingAdminController loads global settings | Reuse exact claim eligibility including enabled queue, retry and partition ordering; keep waiting counts independent of pause | DashboardDueCountRespectsPartitionOrderingRetryAndPause in existing opt-in SQL fixture; not run. |

Native German mutation policy is a separate finding; not changed by the permission fix. Dashboard DueMessages is a snapshot, not a promise of immediate claims while the worker is down. No change to scheduling or message delivery.

## Phase 2 — independent SMS history persistence

Native reuse: read MultiSms README, SmsGatewaySender, ISmsHistoryWriter implementation, module Startup and native dbcontextfactory.md. Use the already registered pooled IDbContextFactory<SmartDbContext> only for history writes and cleanup; retain scoped read-only admin queries. Suppress ambient TransactionScope while writing; each attempt reloads the committed history row in a fresh context and saves parent metadata plus attempt together. No new table, no change to transport/failover, OTP privacy policy or public API. The caller retains detached metadata and never flushes unrelated tracked entities. History remains best-effort, including if independent SQL operations are blocked or fail. Existing cleanup cadence retained. SQL regression SmsHistoryNeverFlushesCallerBusinessChanges checks unrelated caller changes remain uncommitted while message and attempt persist in an isolated test database. Not executed. Verify real native hooks/pooling and SQL transaction behavior before deployment.

## Phase 3 — technical SKU search

Native reuse: read search.md, Storefront README.search, ProductCatalogQueries.SearchSourceAsync, CatalogText, StringExtensions.Persian and Core TermSearchProduct.CreateExpression. Native excludes SKU from Persian normalization, while Storefront simple Persian path folded it. Preserve native search mode and raw term for SKU only; localized names and short descriptions continue normalizing, all three endpoints share SearchSourceAsync, advanced/non-Persian search stays native. Null-safe raw field comparison; no stored SKU, data, API shape or ACL change. Six source-only cases for exact/prefix/contains and null, including Arabic/Persian variants. SQL equality remains dependent on database collation and existing parsing differences. Not run.

## Phase 5 — Varanegar catalog application capability

Native reuse: read ERP README.catalog-application, README.order-dispatch, VaranegarProvider and VaranegarSettings, IErpCatalogApplicationProvider, ErpProviderResolver, ErpCatalogApplicationService.RunPageAsync, ErpCatalogApplicationPolicy, ErpOperationRunner and ErpNativeOrderGuard. Declare existing implemented capability; it inherits IErpProductProvider and IErpInventoryProvider. Preserve all prior capability identities, method bodies, default read-only switches, validated units, connection enabled, enabled/scheduled operation and native policy. No configuration edits or ERP calls. Existing previously opted-in and scheduled routes may now run: explicitly review/disable those routes before deployment, then opt in after verifying currency, tax, inventory ownership, quantities and source mapping. Paid-order dispatch remains guarded by its own approval and order-write policies. Added resolver/default-disabled regression using fake HTTP; not run. Also corrected a static source defect in ErpNativeOrderGuard.RebuildEvidenceAsync after earlier extraction: call its own BuildAsync instead of undefined nativeOrders receiver (confirmed caller is ErpNativeOrderQueue); no behavior or contract change intended. This fix is on the follow-up branch only.

## Phase 4 — post-commit registration notification

Native reuse: read native EventPublisher, ConsumerInvoker, IEventPublisher, CustomerRegisteredEvent and events.md, plus Messaging registry, local transport and module documentation. Dispose the committed registration transaction before invoking the existing native event; only the database work is in the DbUpdateException rollback handler. On subscriber failure log the failure, clear tracked changes, reload the committed customer and enforce the existing login policy. Never automatically replay the arbitrary native subscriber chain, because a subscriber may have already performed an irreversible external action. A reliable registration-specific outbox event with audited idempotent subscribers is a separate remaining integration requirement: native event dispatch may have external effects or depend on request context, and local inbox handlers prohibit external effects inside their transaction. No generic event replay or unregistered outbox destination was added. Registration event delivery is still best-effort; validate faulting subscriber, committed identity/OTP, login policy and downstream tracking in staging. No build/test run.

## Phase 6 — verified-only payment settlement wiring

Native reuse: read OnlinePaymentEndpointWorker, OnlinePaymentLifecycle, provider callback parsers and OnlinePaymentCoordinator, native OrderProcessingService.MarkOrderAsPaidAsync, OnlinePaymentSettlementPolicy/Service and PaymentAppliedOutbox. Register the existing settlement service in module DI. The already-correlated callback path can invoke it only when the coordinator returns AlreadyVerified for persisted Succeeded evidence. The settlement service independently revalidates the store, payment attempt, amount, order identity, currency, duplicate references and reservation, using its existing serializable transaction and outbox. Non-applied outcomes require reconciliation. A provisional callback cannot invoke settlement, mark an order paid or manufacture verification evidence. Added opt-in local SQL regression for both preverified replay and provisional response, with fake bank and native service; not run. No new routes, settings, migration, payment activation, credentials or provider requests. IMPORTANT: the current three provider adapters still produce provisional observations only. Authoritative merchant-specific finality/amount binding and safe native event consumers must be verified before enabling live providers; this change is wiring, not a complete PSP settlement implementation. No automatic replay of ambiguous bank requests. Existing verified records remain subject to normal settlement guards.

## Release checklist

Five of the seven requested findings have implementation fixes; registration post-commit failure isolation and verified-only settlement wiring are implemented but reliable registration event delivery and authoritative bank confirmation are not complete. No build/test execution. Review opted-in ERP schedules and native payment event subscribers; run the source-added regression cases against an isolated environment before releasing. No API payload shape changes, schema migrations, production DB writes or external calls were made.

## Phase 7 — provider-specific finality

Native reuse audit (AGENTS.md, module README, coordinator, adapters, provider clients, PaymentAttempt/Map, settlement policy/service, native endpoint worker and SQL fixtures):

| Requirement | Native source | Decision | Verification |
| --- | --- | --- | --- |
| Persist verified money | PaymentAttempt.RecordVerifiedPayment; OnlinePaymentCoordinator.PersistConfirmationAsync | Extend the existing observation with optional authenticated amount binding. Persist observation and verified transition in one transaction. Duplicate merchant references remain unresolved; existing unique index is retained. | SQL callback replay and fresh evidence cases |
| Zarinpal v4 | ZarinpalClient.VerifyAsync | Reuse exact original merchant/authority/amount request; 100/101 plus valid reference, reject contradictory amount/authority. No synthetic reported amount. | SQL existing 101 case; real merchant pending |
| PNA | PardakhtNovinClient.ConfirmAsync | Only fresh status 0 with matching token, positive RRN and exact echoed amount promotes. Status 2 or omitted amount stays provisional. | SQL fresh evidence and missing amount cases |
| Mellat | BehpardakhtClient.VerifySettleAsync | Preserve provisional response: public documentation describes combined finality but the terminal's amount binding (including discounted payments) and unique external invoice namespace are not verified. | Existing SQL provisional case; merchant staging required |
| Native settlement | OnlinePaymentEndpointWorker, OnlinePaymentSettlementService, PaymentAppliedOutbox | Reuse the verified-only path for new and replayed evidence, no API or schema changes. | SQL one native Paid transition and one outbox row |

Public references: https://github.com/fanishah/zarinpal-pay/blob/main/README.md ; https://github.com/shetabit/multipay/blob/master/src/Drivers/Pna/Pna.php ; https://www.scribd.com/document/1001735011/Mellat-PGW-Tech-Doc-Ver-1-39-Fa . These are public examples/copies, not authenticated merchant contracts. Live release still blocked; no retries of uncertain bank operations, no automatic reversal, no provider calls, no build/test execution. Native event consumer audit and recovery of ambiguous bank results remain open.

## Phase 8 — verified payment recovery

Native reuse audit: PaymentReconciliationTask / ITaskStore (DbTaskStore.GetOrAddTaskAsync), PaymentAttempt/Map, OnlinePaymentCoordinator, native store context, OnlinePaymentSettlementService, and ZarinpalClient. Reuse native scheduler via a separate disabled-by-default descriptor (no new table); preserve monitor behavior, existing activation and credential identity. Fresh scope for each payment, virtualize the persisted store before resolving native settlement. Keyset paging and cancellation avoid unbounded result loading. Verified-but-not-applied payments go through existing settlement, never a new bank charge. For Zarinpal, official Inquiry https://www.zarinpal.com/docs/paymentGateway/otherMethods/Inquiry and Verify https://www.zarinpal.com/docs/paymentGateway/connectToGateway establish recovery protocol; first claim via existing coordinator, previously claimed operation requires VERIFIED inquiry and 101 amount-bound Verify, same revision, unique reference and no contradictory historical evidence. Existing reservations remain held for other results. Tests: client inquiry and nonverified repeat cases; real scheduler and native side effects require staging. No build/test execution, live bank calls, API change or migration. New schedule requires explicit enable after staging because native order event consumers and request-independent behavior are not fully verified.

## Phase 9 — durable OTP registration fact

Native reuse audit: Identity/SmsOtpLoginService, native UserManager and verified phone, Messaging/IOutboxPublisher, local inbox transaction and MessageHandlerRegistry, native IActivityLogger/ActivityLogger and KnownActivityLogTypes.AddNewCustomer. Required module dependency is Messaging (already used by PaymentGateway/ERP); no new tables, routes, OTP fields or external event infrastructure. Stage identity.customer-registered v1 in the same SQL transaction as the first verified phone registration and consumed OTP; verify the binding and immutable outbox row were saved before commit. No message for existing sign-in/enrollment, no OTP/phone/email in payload; deterministic registration ID in a separate namespace. Register one local activity subscriber, respecting native activity settings and skipping deleted or identity-changed customers. It uses the existing transactional inbox; no SMS, email, ERP call or extra commit. Preserve the existing native CustomerRegisteredEvent best-effort post-commit; replaying arbitrary unknown consumers remains intentionally forbidden. The new fact supports explicit additional transactional subscribers; existing consumers must migrate individually if they require guaranteed delivery. Source tests cover stable envelope and routing; SQL registration/rollback and native logging need staging. No build/test execution.

### Phase 10 — Mellat standard sale settlement

- Reuse the version-bound credential bundle and native admin configuration. A merchant-confirmed standard full-amount, exclusive order-ID namespace contract is explicitly required; legacy bundles default to false and history freeze is preserved.
- Authenticated combined VerifySettle 0/45 is final only under that contract. Code 43 permits one separate Settle under the durable claim; uncertain results remain reserved. Callback FinalAmount may contradict but never establish evidence.
- Source: publicly accessible Mellat Internet Payment Gateway guide v1.39; actual terminal contract and staging tests remain mandatory. No migration or storefront API change. Fake SQL cases cover default and confirmed terminal outcomes; not executed.

### Phase 11 — Mellat read-only recovery

Reuse the existing recovery scheduler, immutable merchant credential resolution, revision-checked shared evidence persistence and native settlement. Mellat Inquiry requires a previously claimed sale reference; code 45 alone establishes completed settlement under the confirmed standard contract. No automatic replay, reversal, or release on ambiguous results. Source: Mellat guide v1.39, Inquiry and response code tables. Build/test/live verification not run.

### Phase 12 — bank inquiry and refund transport

Native reuse audit: PaymentAttempt/Map holds purchase identity and one reservation; native OrderProcessingService.Payment.cs RefundAsync/PartiallyRefundAsync immediately increments RefundedAmount after the provider returns, so it cannot accept an asynchronous bank acknowledgement. PaymentMethodBase refund flags remain false. OrderNote has no structured immutable identity or refund reservation; the existing outbox prohibits external financial side effects in local handlers. No schema change is approved for this phase under AGENTS.md. Do not repurpose either as a financial ledger.

| Requirement | Native source | Decision | Verification |
| --- | --- | --- | --- |
| PNA read-only inquiry | PardakhtNovinClient, MerchantCredentialStore, PaymentGatewayAdminController.Details | Candidate POST to publicly listed TransactionInfoByToken using existing pin/token shape; strict flat response observation and no finality inference. Admin POST uses selected store and native read permissions/antiforgery. | Fake transport exact amount, mismatch, duplicate keys |
| Mellat reverse and refund | BehpardakhtClient SOAP transport; PaymentMethodBase | Internal wire-only methods, no caller, no automatic refund, no new status mapping. Refund initial 0 is pending, not completed. | Fake refund SOAP amount and request ID, bounds and response tests |
| Durable refund application | Native order refund/offline lifecycle; PaymentAttempt | Requires separate durable refund intent, unique provider request ID, amount reservation, final provider inquiry and transactional application. No speculative reuse of order notes or message tables. | Pending schema approval and PSP finality contract |

Sources: https://wordpress.org/plugins/pars-kit/ (PNA endpoints; request/response format for Inquiry is a candidate, Reverse payload/finality not established), https://github.com/shetabit/multipay/blob/master/src/Drivers/Pna/Pna.php (pin/token confirmation), https://www.scribd.com/document/1001735011/Mellat-PGW-Tech-Doc-Ver-1-39-Fa (sections on reversal and refund: 0 is initial acceptance only; separate refund inquiry guide required). No active financial reversal entry point, no live request, no schema, no API contract change, no build or test run.

### Phase 13 — durable refund foundation

Approved module schema extension: PaymentRefund / PaymentRefundMap and FluentMigrator RefundFoundation. Native Order.RefundedAmount remains authoritative for applied refunds. PaymentAttempt keeps the original payment identity; ReturnCase concerns returned items, not a financial transfer. OrderNote has no safe unique request ID or concurrency token. The new intent uses a stable bank request ID derived from the persisted row identity in a disjoint Int64 namespace, unique idempotency key and filtered active reservation, status, audit actors and concurrency token. Pending/unknown responses retain the reservation. Existing native partial/full refund APIs are synchronous and cannot represent a pending PSP response. No schema execution. Domain tests and existing isolated migrated SQL fixture updated; not run.

### Phase 14 — Mellat refund administration

| Requirement | Native source | Decision | Verification |
| --- | --- | --- | --- |
| Draft and history | PaymentGatewayAdminController, PaymentAttempt/Map, Order.RefundedAmount | Store-scoped native admin permission and antiforgery; durable refund intent, single active reservation and key replay; exact paid native order and prior applied ledger balance required. | Domain tests and relational fixtures |
| Submit once | BehpardakhtClient.SubmitRefundAsync, MerchantCredentialStore, existing payment transaction pattern | Version-bound independent refund contract flag defaults false; claim and check before external call, no transaction across HTTP, no retry; duplicate tracking/timeout pending or unknown. | Fake transport and SQL tests |
| Final accounting | IOrderProcessingService.RefundOfflineAsync/PartiallyRefundOfflineAsync | Separate authorized operator attests independent official report; exact request ID/amount/tracking; reuse native bookkeeping without PSP call, atomic ledger/order update. Native partial method always sets PartiallyRefunded, so exact final balance normalizes to Refunded in same transaction. | SQL tests; native real side effects need staging |
| Automatic finality | Mellat guide v1.39 refers to separate refund inquiry document | Not inferred from code 0; no automatic refund result lookup or retry. Reversal transport stays unwired. | Obtain final inquiry contract and real merchant validation |

Operational caveat: native offline and external refund writers cannot be universally blocked from this module alone. Do not enable refund submission until exclusive workflow and ACL controls are validated. The existing immutable merchant history freeze is retained. No actual bank call, Build, Test or migration execution.

### Phase 15 — refund regression cases

The existing local-only SQL fixture now isolates each scenario rather than sharing a database across credential-history cases (the immutable configuration rule would otherwise cause test-order failures). Added source tests for committed claim before fake bank I/O, amount bound, store scope, idempotency, accepted-but-pending, independent review, two partial refunds reaching full native status, disabled merchant flag, unknown response and retained reservation. Existing admin contract tests verify antiforgery on new writes. Tests were not run.
