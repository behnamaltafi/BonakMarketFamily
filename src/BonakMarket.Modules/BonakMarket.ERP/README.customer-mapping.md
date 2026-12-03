# ERP customer mapping — phase 3

## Scope and dependencies

This phase depends on the standalone customer capability (PR #29). It adds only ERP module files: persistent customer relationships, guarded state transitions, an explicit ensure service and protected administration. No local Customer profile, identity, login, registration, JWT, checkout, OData, messaging, scheduled task or other module is changed. No public endpoint or event handler calls the service. Phase 2's opt-in ERP customer-write configuration is still required.

Use an enabled Customers operation for the intended company. Keep the SourceCode stable for the external customer identity namespace (including branch/database boundaries where IDs are reused). A route switch to another source does not reuse the old mapping. Existing mappings remain visible in administration. Do not silently rotate sources during pending creation; reconcile outstanding operations before changing the route. PR #27 remains a separate dependency for the confirmed live login wire contract.

## Persistence

The ERP FluentMigrator migration creates ErpCustomerMapping and no other table.

- Unique (CompanyCode, SourceCode, CustomerId): one relationship per native customer in an ERP identity namespace.
- Filtered unique (CompanyCode, SourceCode, ErpCustomerId): one owner for a non-null ERP identity; multiple pending rows may have null IDs.
- Globally unique stable ReferenceCode: generated once per relationship and retained through retries, unlinking and reconciliation.
- Status, error code, last lookup, last successful identity confirmation, created/updated UTC, last reviewer ID/time, ambiguity approval and optimistic revision.
- Foreign key to the native Customer table; hard deletion cascades only to the mapping, not to the ERP customer. Soft-deleted or ineligible customers cannot be linked or ensured. Unlink removes the local relationship only; it never deletes the ERP customer. No mobile, national code, address, credit, or profile snapshot is stored in this table.

Down is forward-only, preserving mappings and uncertain-write state. Validate the new schema, indexes and cascade on a disposable SQL Server database before deployment. Review native GDPR/anonymization and retention policy before using mapping metadata for reporting; no anonymization integration is added in this phase.

## State transitions

| Current state / condition | Result |
|---|---|
| No mapping, explicit lookup | PendingLookup, then NotFound, Failed or RequiresReview |
| Successful lookup, no candidates | NotFound; no ERP write |
| One or more candidates without an approved relationship | RequiresReview; no automatic account linking |
| Approved link to a verified candidate | Linked |
| Previously linked identity still matches | Linked, update last confirmed time |
| Previously linked identity mismatches | RequiresReview; retain IDs until explicit unlink |
| Read failure | Failed (or preserve RequiresReview when reconciliation is pending); never NotFound |
| Explicit ensure, full native profile, no candidates, valid write configuration | Persist PendingCreation before POST |
| Confirmed create, read back ID, code and both identity keys | Linked |
| Any uncertain post-submission result, cancellation or error | RequiresReview, or durable PendingCreation if cleanup cannot persist |
| Unlink | RequiresReview; clear active external IDs, retain reference |
| Operator confirms no prior write remains in progress, upstream reference absent and fresh lookups empty | NotFound; future explicit creation allowed |

An informational response without confirmed identity, a warning, an ERP business rejection, malformed response or a lost response after durable intent must not cause automatic replay. There is no guarantee of upstream idempotency from ReferenceCode; use the ERP administrator to reconcile it. The operator must independently verify a selected candidate, or verify absence/no pending ERP work before resetting. Repeated lookups never clear a review state automatically.

## Application service

Inject ErpCustomerMappingService into a dedicated trusted application scope:

- FindMappingAsync(customerId, companyCode, ct) and GetSyncStatusAsync: persisted state in the current enabled route's source; not a fresh authorization/identity assertion.
- LookupCustomerAsync(customerId, companyCode, ct): read native verified phone, optional national code, and bounded ERP candidates; stores state but never creates or updates an ERP or local customer.
- LinkCustomerAsync(mappingId, revision, externalId, reviewerId, ct): explicit reviewed selection; rechecks candidate and native identity, rejects an already-owned ERP ID, and prevents replacing a linked ID without unlinking first. Independent identity confirmation is mandatory at the admin boundary.
- UnlinkCustomerAsync(mappingId, revision, reviewerId, ct): local unlink, with review required before a future write.
- ConfirmNotCreatedAsync(mappingId, revision, reviewerId, ct): operator-only reconciliation after independently verifying reference and no in-flight external operation; rechecks phone/national-code lookup, requires no existing external ID.
- EnsureCustomerAsync(customerId, companyCode, request, ct): future explicit checkout entry point, currently uncalled. Revalidates linked identity or checks absence, validates create configuration, persists write intent, and creates a single customer through the configured provider. The service fills ReferenceCode, Mobile, NationalCode, FirstName and LastName from native data; the caller must supply remaining ERP-required master data and reviewed address/store fields.
- GetPageAsync: native paged list, company/customer/status/external ID or code filters.

The Core IStorefrontSmsProfileService bridge is optional and is implemented by Identity's existing CustomerProfileService. Read its verified phone, never Customer.Username or GenericAttributes.Phone. If not installed or ambiguous, fail closed. Use native customer eligibility and profile completion; do not assume that a self-reported national code is independently verified. Existing candidates require operator review, even when both search keys match. If duplicate candidates exist, explicit approval is possible only when the selected ID is returned by both searches and a national code is present; later revalidation still checks both keys. A bounded search may omit a match among more than two results; do not infer identity or absence outside the configured branch and supported stored formats.

The existing SQL Server company application lock serializes mapping operations with product staging, connection edits and route updates. This intentionally prioritizes consistency over concurrency within a company. Recheck route and connection revisions inside the lock. The mapping revision rejects stale admin forms; SQL unique indexes are the final duplicate guard. No database transaction spans remote HTTP, and a clean independent unit of work is mandatory so the durable intent cannot be rolled back by an outer checkout transaction. No arbitrary changes to other tracked entities are committed. The native identity is reread before link or commit; it is not locked against concurrent Identity updates, so future consumers must revalidate before financial or order use.

## Administration

Admin / Settings / ERP Integration / Customer mappings. List and filter local IDs, company, status, ERP IDs/codes and see reference, last verified and last reviewer information. Lookup is an explicit POST using the configured source. The candidate page shows only the ID/code, name/store and branch; it does not display full personal or financial data. The controller inherits native admin authorization, configuration permission, antiforgery and additionally checks Customer.Read and Customer.Update for mutations. Impersonation is blocked, pages are non-cacheable, stale revisions are rejected. There is no create or update ERP customer HTTP action.

English and Persian module resource XML files use the existing Plugins.ERP root key; startup localization imports new missing entries. German files are deliberately not introduced because the project is moving to Persian/English.

## Merge gate / acceptance cases (not executed)

1. Build on .NET 10; run existing ERP provider tests. Verify module discovery and DI resolution with Identity installed and absent.
2. On disposable SQL Server, apply migration to both fresh and existing installations. Check filtered unique external index with multiple nulls, local/source uniqueness, reference uniqueness, FK behavior, no changes to native Customer schema, rerun startup without duplicate migrations/resources.
3. Lookup: no match, one candidate, duplicates, provider error, missing verified phone, guest/system/admin/deleted/inactive customer, absent profile bridge, local identity changed during lookup, mismatched source, cancelled request.
4. Mapping: explicit link only, duplicate ownership, ambiguous selection with both keys, stale revision, route change, unlink, manually reconciled absence, no automatic link or write after lookup.
5. Ensure: existing mapping does not POST; profile incomplete, candidate exists, disabled writes and invalid fields do not POST. With fake ERP, verify durable PendingCreation exists before first POST, successful read-back binds once, no automatic replay after rejection/timeout/malformed response, crash after remote commit before local save, read-back failure and stale identity. Verify independent-unit-of-work guard, concurrent requests across app nodes, route edits and uniqueness constraints.
6. Verify admin permission matrix, antiforgery, impersonation denial, no-cache response, native paging/filtering, localization and absence of raw phone/national code/financial data in list or logs.
7. Test only with synthetic customers in staging. Confirm PR #29's OData filters and write contract, PR #27's live login configuration, ERP customer status semantics and upstream reference reconciliation policy before enabling writes or wiring checkout.

No automated test project files were modified to respect the module-only scope; this checklist is not a substitute for executable tests or runtime verification.
