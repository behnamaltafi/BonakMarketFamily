# Custom module quality refactor

Base: develop at 1b71af9a4c7f110cd034b427df146a45ed914071. Scope: StorefrontApi, ERP, Identity, PaymentGateway, Messaging and MultiSms, plus their targeted tests. No changes to inherited modules, Core, schema, CI/CD or production. Keep routes, request/response shapes, JSON names, status codes, validation semantics, permissions and Swagger contracts unchanged. Obtain explicit owner approval before any breaking API change. No new generic repository, unit of work, or speculative abstraction. Keep existing XML documentation.

## Phase checklist

- [ ] 1. AGENTS.md compliance. Started: MultiSms sender logging uses native property injection; update its constructor test call sites. Remaining: inspect logger use, internal async names, NRT, docs, localization and line endings across the six modules; do not change HTTP actions or nullability metadata without compatibility review.
- [ ] 2. StorefrontApi: extract checkout confirmation workflow from the controller; keep native order placement, reservation, idempotency, status codes and DTO contracts. Review DTO organization without changing wire contracts.
- [ ] 3. ERP: separate customer lookup, mapping and registration responsibilities; review shared ProductsKey lock for safe contention reduction; retain durable pending/reconciliation semantics.
- [ ] 4. Identity: separate OTP challenge/quota logic from login and phone verification; distinguish expected concurrency from unexpected database errors; retain security semantics.
- [ ] 5. PaymentGateway: review generic adapters and delegate complexity; simplify only where justified; retain durable attempt, verification, idempotency and reconciliation.
- [ ] 6. Messaging: review duplicated claim logic and scope management; avoid a generic engine; preserve lease, concurrency, retry, dead-letter and transaction behavior.
- [ ] 7. MultiSms: review optional test-only dependencies and provider lookup cost; keep routing and ambiguous-send safety.
- [ ] 8. Build, targeted tests, SQL integration where required, final diff/native reuse and API contract review. No merge before verification.

## Phase 1 — Native Reuse Audit

| Requirement | Native source | Decision | Gap / justification | Verification |
| --- | --- | --- | --- | --- |
| Contextual logging | src/BonakMarket.Core/Platform/Logging/Bootstrapping/LoggingModule.cs; dev-docs/advanced/di-best-practices.md; AGENTS.md | Reuse native ILogger property injection and NullLogger default | SmsGatewaySender injected a typed logger via constructor; change only the internal DI construction and test call sites | SmsGatewaySenderTests, SmsHistoryTransportTests, SmsTemplateRoutingTests; build and confirm native logger injection |

No endpoint, DTO, persistence, authorization or provider behavior changed in this commit. Targeted tests are updated, not executed. Build and git ls-files --eol are unavailable in the connector-only editing environment; source is written with CRLF. Continue Phase 1 before proceeding to Phase 2.
