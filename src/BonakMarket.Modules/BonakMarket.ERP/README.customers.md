# ERP customer operations — standalone provider

Scope of the standalone provider: read, search, create and update Varanegar customers inside BonakMarket.ERP only. The optional [phase 3 customer mapping](README.customer-mapping.md) builds on these operations. No local Customer profile changes, login, registration, JWT, checkout, event handlers, scheduled customer sync, outbox/inbox integration, or external customer HTTP endpoints are introduced.

## Source and confirmation

Varanegar_ThirdParty_Webservice_01, section 15 (printed pages 33–34), documents ThirdPartyCustomerListOData and its 54 columns. Section 7 (printed pages 16–18) documents CreateCustomer, ActionType, CustItems, ReferenceCode and the MessageType/ExtraInfo results. This implementation follows that source; deployed paths, filters, body binding and response shapes still need real integration verification. In particular, the document names a body List<CustItems> but does not show a JSON sample. The candidate wire body is a single-element JSON array; do not enable writes until it has been confirmed on a disposable/staging ERP. The provider sends ActionType=1 for create, ActionType=2 for update, with CustId only for update. MessageType 0 is informational, 1 error, -1 warning. The code only treats a consistent informational response with a valid returned customer ID and code as confirmed success.

## Configuration

Install ERP and configure the existing connection. Keep its credentials and authentication settings separate from provider JSON. Add the following fields to ProviderSettingsJson, preserving its other options:

```json
{
  "CustomersPath": "ThirdPartyCustomerListOData",
  "CustomerWritePath": "api/ThirdPartyCustomerAPI/CreateCustomer",
  "EnableCustomerWrites": false
}
```

ODataPrefix defaults to odata/. Configure the Customers operation for the intended company and connection in Admin / Settings / ERP Integration / Operations. Leave ScheduleEnabled off. Use Test saved connection or Preview route to verify a single read; the admin response returns only a status/count, not customer data. No admin write endpoint is provided.

The existing HTTPS-only destination allowlist, same-origin policy, credentials protection, bounded transport, and token cache remain in force. PR #27 handles the separately observed Varanegar login contract; it is not included in this branch. Deploy the correct login configuration before live verification.

## Application service

Inject ErpCustomerService in a future trusted module or job; pass a server-resolved company code, never a caller-controlled tenant selector. All methods require an enabled Customers route:

- GetCustomersAsync(companyCode, skip, take, ct): bounded page (1–100) ordered by CustId.
- FindCustomerByMobileAsync(companyCode, mobile, ct): exact match on common Iranian phone forms.
- FindCustomerByNationalCodeAsync(companyCode, nationalCode, ct): exact string match (10/11 digits, leading zeros retained).
- FindCustomerByIdAsync(companyCode, externalId, ct): exact positive numeric CustId.
- CreateCustomerAsync(companyCode, request, ct): explicit single-customer write, disabled by default.
- UpdateCustomerAsync(companyCode, externalId, request, ct): explicit full customer submission, disabled by default.

Lookups return at most two candidates: 0 = no match in the queried branch and supported storage formats; 1 = candidate, not proof of identity; 2 = ambiguous. Never automatically select the first duplicate. ERP unavailability, malformed results, unsupported filters, and response mismatch propagate as errors and must not be interpreted as NotFound. Lookup filters are built from fixed fields and validated literals and returned rows are checked against the requested predicate. Phone inputs normalize Persian/Arabic digits, spaces, hyphens, and common international forms; queries cover common unformatted stored variants, not every possible formatted or Unicode representation. National code validation here is structural only; no claim of identity verification.

## Writes and operational safety

Set EnableCustomerWrites=true only for a verified staging or explicitly approved production connection. Configure required ERP reference/master data (customer type, registration type, class, activity, level, city and distribution defaults) with the ERP administrator; no invented defaults are applied. Create requires a stable caller-supplied ReferenceCode and at least one valid mobile/national code; update requires an existing unique CustId and complete documented required fields. Optional null fields are omitted. Confirm how the deployed ERP treats omitted optional fields on update before enabling it.

The company-scoped SQL Server application lock already used for route/connection editing serializes writes through ErpCustomerService and guards route revisions. Preflight lookups reduce duplicate creation and identity conflicts within the selected branch. Neither that lock nor ReferenceCode guarantees upstream idempotency, company-wide uniqueness, or isolation from external writers. No automatic POST replay occurs (including after a 401); transport or unparseable response after submission reports customer_write_outcome_unknown. Reconcile with ERP before any retry. Warning/mixed/incomplete results require review; provider messages can contain personal data and must not be logged or sent to the mobile application. Never map a rejected or uncertain result. No automatic registration, synchronization or profile enrichment runs in this phase.

## Verification checklist (not executed)

1. Build the module and solution; run existing ERP provider regression tests.
2. With a fake HTTP handler verify CustId ordering, skip/top bounds, encoded filters, common mobile variants, exact string NationalCode, malformed input rejected before network, two matching candidates, rejected mismatching rows, no-match versus transport failure, same-endpoint pagination and all 54 wire fields.
3. Verify disabled writes issue no HTTP calls; required field validation, optional omitted fields, ActionType 1/2, stable reference, numeric CustId only for update, duplicate detection, no retry after timeout/401, and result classification for success, warnings, errors, malformed and mixed responses.
4. Verify company route selection, simultaneous writes/route edits, existing configuration compatibility and no PII in admin preview.
5. On isolated ERP verify login, $filter/$orderby/$top/$skip, pagination and stored mobile formats. Confirm body list binding, response envelopes, status/error semantics, master data defaults, update field semantics and ReferenceCode uniqueness with the provider. Run create/update against synthetic staging data only, then reconcile manually before enabling real writes.

No new tables/migrations/dependencies are required. No external project or test project was changed under the requested module-only scope.
