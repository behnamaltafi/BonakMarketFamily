# ERP customer profile preview — phase 5

## Scope and usage
A trusted application service and admin-only preview, entirely within ERP.
No changes to Login, Identity, StorefrontApi, Checkout, Core, events, messaging,
database schema, customer or address persistence. No scheduled enrichment.
The service is intentionally a read-only proposal, not an update command.

ERP Integration > Customer Mappings > Profile preview (linked rows only).
Call ErpCustomerMappingService.GetProfilePreviewAsync(customerId, companyCode,
ct, expectedSource, expectedRevision) from a trusted server scope; resolve the
company/customer from authorized context, never trust mobile-supplied IDs.
Admin POST reuses Customer.Read, native configuration permission, antiforgery,
no impersonation and no-cache response. The form pins source and revision.

## Identity and field policy
- Use an enabled Customers route, its current source and a Linked mapping.
  Acquire the existing company lock, recheck route/configuration, check mapping
  revision, read verified phone via IStorefrontSmsProfileService and require a
  non-empty valid local national code via native NationalCodeValidator.
- Recheck both identities against the mapped ERP ID, preserve approved ambiguity
  rules, and retrieve that exact ID. Reject a mismatch, missing link, disabled
  route, stale source/revision, unavailable ERP or changed native identity.
  Matching keys are not independent proof of national identity. The existing
  human-reviewed linking policy remains in effect.
- A customer without a local national code cannot use this preview to obtain it.
  The original onboarding flow remains responsible for collecting it. Neither
  national code nor verified phone is returned as a profile value.
- FirstName, LastName, Email, Company (ERP StoreName): compare native values.
  Empty local values become Suggested; existing equal values Unchanged;
  different values Conflict; empty source NoSourceValue; invalid source Invalid.
  Use native field lengths, basic email format screening and treat the native
  accounts.invalid placeholder as empty. No value is truncated or overwritten.
  Suggestions do not guarantee native username/email uniqueness or validation.
- Guild: use native Guild records, active and unique exact-title candidate only,
  never interpret ERP ActivityId as GuildId. All new guild candidates require
  review; existing differing guild is Conflict. No new guild is created.
- City, address and postal code are source-only review fields, not proposed
  native address IDs or comparisons with saved address records. Province/city,
  ownership, required address fields and duplicate checks remain native address
  service responsibilities in a future integration. No address is created.
- Commercial status, credit, financial details, role assignment, tokens,
  username, credentials and raw ERP payload are not exposed in the preview.

Returns an ephemeral preview with current/source values, status, mapping
revision and retrieval UTC. No cache, profile snapshot table, write, event or
retry is scheduled by preview. Native identity is reread before returning;
there is no cross-module lock on concurrent profile changes. Preview can become
stale after return; a future apply operation must repeat authorization and
freshness checks and use native profile/address validation and persistence.

## Native reuse audit
- AGENTS.md; native data access, security, module localization and reuse guides.
- Reuse native Customer, Guild, NationalCodeValidator and
  IStorefrontSmsProfileService. CustomerProfileService and CustomerAddressService
  remain the authoritative update paths; no duplicate validation of their
  complete business rules or new write path.
- Reuse existing ErpCustomerMappingService locking, provider resolver, identity
  matching, operation router, protected admin controller and Plugins.ERP
  localization. Add only transient projection and view.
- Extend the internal local identity snapshot to detect changes to email,
  company and guild as well as existing identity fields.

## Merge gate (not executed)
Build .NET 10; run previous provider/mapping/monitoring regression tests.
Check linked/no-link, stale revision, wrong company/source, disabled connection,
duplicate match, approved ambiguity, missing/invalid national code, native
identity change during read, mismatch on exact ID response and ERP errors.
Check empty/equal/conflicting/invalid source values, placeholder email, max
lengths, inactive/ambiguous/missing/exact guild and review-only address.
Verify admin permissions, antiforgery, no-cache, localized UI, absence of
sensitive identity/financial fields in the response and zero DB/ERP writes.
Use synthetic staging customers. No executable external test files changed
under the ERP-only scope; runtime verification remains required.
