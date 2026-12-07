# Custom module quality refactor

Base: develop at 1b71af9a4c7f110cd034b427df146a45ed914071. Scope: StorefrontApi, ERP, Identity, PaymentGateway, Messaging and MultiSms, plus their targeted tests. No changes to inherited modules, Core, schema, CI/CD or production. Keep routes, request/response shapes, JSON names, status codes, validation semantics, permissions and Swagger contracts unchanged. Obtain explicit owner approval before any breaking API change. No new generic repository, unit of work, or speculative abstraction. Keep existing XML documentation.

## Phase checklist

- [ ] 1. AGENTS.md compliance. Started: MultiSms sender and admin controller, and Storefront checkout controller now use native contextual logger property injection; sender test call sites updated. Seven private checkout helpers now use the Async suffix. Nine additional private/internal StorefrontApi helpers (catalog pricing, guest denial, checkout address checks, shipping/payment options and session state) also follow the Async naming rule; public action names remain unchanged. Added missing localized admin display metadata and bilingual hints in MultiSms configuration/template/test center and Identity OTP configuration. Additional native logger fixes: ERP retry runner, ERP scheduled synchronization and SMS history store. Remaining: inspect logger use, internal async names, NRT, docs, localization and line endings across the six modules; do not change HTTP actions or nullability metadata without compatibility review.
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

Additional native logging audit: MultiSmsController inherits SmartController.Logger through AdminController and ManageController; CheckoutSessionsController uses the same ILogger/NullLogger convention. MvcStarter.AddControllersAsServices and LoggingModule provide the existing MVC/Autofac activation mechanism. Preserve all existing action names, attributes, signatures and log templates. Verify CheckoutSessionContractTests and the existing SMS tests, plus DI activation in an installed app. No runtime or build verification has been performed. Existing checkout nullable annotations remain untouched pending an API contract compatibility review.

Phase 1 async naming pass: reused existing IAddressService, IShippingService, IPaymentService and catalog calculation; only helper identifiers and their known call sites were changed. No public controller action or DTO changed. Targeted checks: CheckoutSessionContractTests, StorefrontContractTests, GuestCartContractTests and ProductDetailContractTests. Build and tests pending.

Phase 1 localization audit: inspected configuration models in all six modules, existing module ResourceRootKey values, native LocalizedDisplay conventions, and the MultiSms/Identity form source. Added the missing Fields labels/hints to both module locale catalogs, retained existing keys, and localized the OTP template editor label. No form property, validation attribute, binding name, action or JSON API contract changed. Hidden state and selector collections are not display fields. Verify admin form rendering and validation labels in both locales; runtime verification pending.

Phase 1 logging follow-up: ErpCustomerRetryRunner, ErpSynchronizationTask and SmsHistoryStore now use the same ILogger property injection and NullLogger default as the existing MessagingCleanupTask. Reviewed the ERP and SMS test sources for direct constructor call sites. Preserve retry scope, scheduled task interface (ITask.Run), exception handling, log message templates and history persistence. Verify DI activation and ERP/SMS targeted tests in phase 8; no runtime validation performed.
