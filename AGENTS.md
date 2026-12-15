# AGENTS.md — BonakMarket

BonakMarket is a modular, open-source e-commerce platform built on ASP.NET Core.
This file states the rules that apply to **every** change in this repository.

`dev-docs/` is the authoritative knowledge base. Consult the relevant page before
implementing anything non-trivial — do not reverse-engineer a subsystem that is
already documented.

## Non-negotiable rules

- **Never edit anything under `src/BonakMarket.Web/Modules/`.** That directory is
  gitignored build output — compiled module assemblies plus *copies* of each module's
  `Views` and `wwwroot`. Source files live in `src/BonakMarket.Modules/<Name>/`. A search
  for a `.js`, `.scss` or `.cshtml` file will match both; always take the
  `src/BonakMarket.Modules/` hit. Edits to the copy are silently overwritten on the next
  build.
- **English only** in code identifiers, comments and XML docs. Persian user-facing text belongs in localization resources and localized seed overlays, not hardcoded views or controllers. German is not a supported application language.
- **Do not rewrite existing XML documentation comments** (including `<inheritdoc/>`)
  while changing code. Preserve them verbatim; touch them only when the documentation
  itself is wrong. New public members do get docs.
- **Database changes use FluentMigrator, not EF Core migrations.**
- **Sass is compiled with native embedded Dart Sass.** Existing stylesheets use
  `@import`; keep that style until the Sass module-system migration is planned.
- **No new heavy client-side dependency** without asking first.
- **Do not add eager O(n) work to constructors.** Where work was previously deferred,
  keep it deferred; justify any new up-front cost.

## Native-first capability discovery (mandatory for every feature)

Before writing or changing feature code, produce a short, source-backed **Native Reuse Audit** in the PR description (or implementation notes). Read the relevant `dev-docs` and inspect the actual target branch, not just the default branch, upstream docs, file names or prior chat. Trace the existing native end-to-end implementation from admin/public controllers, components and views through services, query extensions, domain entities, settings, permissions, localization, migrations, and tests. Enumerate directories or search the checked-out tree when code search is unavailable. Search synonyms (e.g. consumer/retail/MSRP/compare price, bestseller/report/homepage, wallet/credit); inspect ERP and other modules for overlapping ownership. Do not assume a capability is absent because one search failed.

For every acceptance criterion record: requirement | native symbol + source path | reuse decision (reuse, thin adapter, extend, or new) | reason for any gap | verification test. Reuse native business logic, persistence, settings, pricing, validation and lifecycle as the sole source of truth. A storefront adapter may add DTOs, strict security scopes, SQL composition and transport; it must not copy calculations, create parallel tables/settings or bypass native authorization. If a native capability differs in semantics, document the exact difference and explicitly justify the smallest extension. Do not change Core, OData, other modules, schema or CI/CD for a module-scoped task without explicit approval. If discovery is incomplete, report the gap rather than claim no native feature exists or implement a speculative duplicate.

Before merge, verify the audit against the final diff, check existing settings/admin UX, build and run targeted tests including relational SQL translation and actual provider integration when queries change. Record unexecuted tests and blockers; no unverified claim of successful build or deployment. Review new public contracts for frontend compatibility, units/currency, ACL, store/customer ownership, and shared paging/filtering. See `dev-docs/framework/web-api/native-reuse-audit.md` for the reusable checklist and storefront examples.

## Domain ownership and native change approval (mandatory)

- **Choose the domain owner before implementation.** Identify the business capability, its authoritative data, lifecycle, invariants, existing native implementation, and intended consumers. Document the chosen project/namespace, dependency direction, and reuse decision in the Native Reuse Audit before writing feature code.
- **Core owns shared commerce capabilities** that exist independently of a delivery channel (e.g. shopping lists, cart, orders and their business rules). Put the authoritative entities, persistence, invariants and domain/application services in the appropriate Core subsystem when Core is the correct owner. Keep genuinely optional, provider-specific or module-owned capabilities in their owning module; do not move them into Core merely because multiple callers exist.
- **StorefrontApi is a delivery adapter, not an alternative business domain.** Keep HTTP contracts, DTOs, request authentication/authorization, transport mapping and API-specific orchestration there. Reuse the authoritative domain services; do not duplicate entities, tables, business rules, pricing, lifecycle or settings just to keep changes inside StorefrontApi. Dependencies point from the adapter toward the domain, never from Core toward StorefrontApi or a frontend.
- **Obtain explicit user approval before changing native project components.** Before creating, editing, moving or deleting code in Core or another original/native project component (including native entities, services, controllers, views, settings, permissions, seed data, schema/migrations and shared infrastructure), present the proposed scope, affected projects/files or subsystems, why native reuse alone is insufficient, alternatives, compatibility risks and verification plan. Wait for explicit approval of that scope before making any such change. General feature approval, approval to create a branch, or permission to edit a custom module is not native-change approval. A materially expanded scope requires renewed approval. Read-only inspection and planning are permitted without approval.
- Never put a Core-owned capability in a custom module or create parallel persistence to avoid the approval gate. If approval is pending, stop the affected implementation and report the blocker; continue only with independently authorized work. Preserve existing behavior and public API contracts; breaking changes require separate explicit approval.
- **Pre-commit review gate:** Review each proposed commit before creating it. Verify domain ownership, correct project/folder placement, inward dependencies, native reuse, approved scope, backward compatibility, security/ownership, performance, error handling, and maintainability (OOP, SOLID, DRY, KISS). Keep one primary type per file and avoid unnecessary abstractions. Fix findings before committing; record unexecuted verification honestly. Do not treat a review of a design document as approval to modify native code.

## Mandatory pre-commit code review (every commit)

- Before creating **each** commit, switch to reviewer mode and inspect the complete proposed diff, the applicable AGENTS.md files, the target branch, and the affected callers/contracts. This is a gate, not a review performed only at the end of a phase or after committing. Review documentation-only commits for accuracy, scope and formatting as well.
- Check correctness, SOLID/OOP (especially single responsibility), separation of concerns, DRY, KISS, meaningful naming, small readable methods, guard clauses, dependency direction, constructor injection, async/cancellation, nullability, error handling and logging. Keep one independently meaningful type per appropriately named file; do not introduce unnecessary abstractions, patterns, services, dependencies, magic values or duplicate logic. Prefer existing native helpers and services over new implementations.
- Check security, ownership/authorization, validation, transaction boundaries, concurrent writes, idempotency, external side effects, resource usage and query performance when relevant. Do not trade correctness or security for simplicity. Preserve existing behavior and features; never remove a feature or change an existing HTTP input/output contract, including routes, status codes, JSON shape or meaning, without the user's explicit prior approval.
- Verify the Native Reuse Audit and module ownership; do not modify native/Core, shared infrastructure, OData, other modules, schema or CI/CD without the required explicit approval. Keep the diff limited to the approved task; never hide a defect, warning or incomplete implementation behind a new abstraction or flag.
- Fix review findings and re-review the updated diff **before** committing. Do not commit known unresolved correctness, contract, architecture or security defects as a completed feature. If verification or a necessary correction is blocked, report the exact blocker and leave the feature non-releasable; obtain scope approval when required. An explicitly identified draft or documentation checkpoint must not be presented as complete.
- Inspect formatting, changed file list, unintended deletions, public API compatibility and appropriate regression tests. Run build/tests when authorized and available; respect an explicit instruction not to run them, but record unexecuted checks and distinguish static review from actual runtime verification. Record the review outcome and remaining risks in the implementation notes or PR, with a meaningful commit message. No claim of passing tests that were not executed.

## Storefront API contract standards (mandatory for every new or changed endpoint)

- Inspect comparable controllers, request/response models, queries, services, security filters, serialization and Swagger on the actual target branch before designing an endpoint. Follow the established `api/storefront/v1` resource routes, HTTP verbs, status-code semantics, parameter binding, camelCase JSON and UTC timestamp conventions. Do not invent a competing API style.
- Keep controllers thin: transport, authorization metadata, model binding and mapping of application results to HTTP responses. Put reusable business policy, orchestration and queries in appropriately named services/policies/query classes. Reuse native business rules and do not duplicate them in DTOs or controllers.
- Define explicit, strongly typed request and response DTOs in `Models/`, one independent type per file, with names and nullability consistent with existing contracts. Reuse existing DTOs (including status, paging, currency and error models) when their semantics match; create a dedicated DTO when they do not. Use typed `ActionResult<T>` for JSON responses and bodyless status responses where appropriate. Never return EF/domain entities, anonymous JSON objects, raw internal service results or provider secrets as a public success contract.
- Accept only input required by the operation; use a body DTO for structured JSON input, and appropriate typed route/query parameters for simple input. Do not invent an empty request DTO or accept redundant customer/store IDs, calculated totals, or internal state from the client. Apply existing validation, paging, filters, sorting, limits, and stable ordering where applicable. Use the existing Storefront permission, strict customer/store scope, ProblemDetails and stable machine-readable error codes.
- Keep money denomination, historical currency, units, status codes and action eligibility consistent with related endpoints and existing native semantics. GET operations must be read-only; state-changing operations must revalidate current server-side state and ownership and handle concurrency/replays appropriately. Never infer payment/refund success from an order status alone.
- Update Swagger descriptions, response types/status codes, security metadata, and representative examples using the existing Storefront infrastructure. Add/update contract and policy tests covering serialization, binding, authorization, error responses and relevant regression cases. Before each commit, compare the frontend-visible contract to the existing one and explicitly identify additions versus breaking changes; obtain prior approval for breaking changes.

## Shared customer API JSON and error contract (mandatory)

Applies to every new or changed endpoint under `/api/identity/v1` and `/api/storefront/v1`, including customer payment endpoints and early middleware failures.

- Both APIs emit camelCase JSON property names, including nested DTOs. JSON request bodies accept both camelCase and PascalCase through the existing scoped formatters. Preserve explicit wire names and dictionary keys; do not change global serialization, native MVC, admin or OData.
- Use the shared Identity-owned `CustomerApiProblemFilter`, `CustomerApiProblemFactory`, `CustomerFieldErrors`, and `CustomerErrorMessages` infrastructure. Reuse the same canonical `application/problem+json` contract in both modules; never introduce a competing error envelope, duplicate error factory, or anonymous error JSON.
- Every canonical error includes the real HTTP `status`, stable snake_case `code`, `title` identical to `code`, localized display `message`, and `traceId`. Preserve existing machine-readable codes and their meanings; do not return exception text, stack traces or internal diagnostics to clients.
- Persian is the default error language; support English via `Accept-Language`. Register new error codes and messages in both existing Identity localization resources (`Localization/resources.fa-ir.xml` and `Localization/resources.en-us.xml`); reuse existing codes when semantics match. Do not hardcode display messages in controllers or services.
- For validation and applicable business field errors, project native validation into optional `fieldErrors` entries containing `field`, `code` and localized `message`. Use the actual camelCase request field path, preserve explicit aliases and array indices, and use `$` for form-wide errors. Retain actual header names (e.g. `Idempotency-Key`). Native validators may still use ModelState/ValidationProblemDetails internally, but never serialize the obsolete `errors` dictionary or reintroduce legacy free-text titles. The frontend consumes `code`, `message` and `fieldErrors`; do not emit duplicate compatibility properties.
- Preserve applicable operational error metadata (e.g. `retryAfter`, `warnings`, `blockers`, `conflicts`, `sessionId`) and HTTP headers, status codes and security semantics. Never collapse all errors into HTTP 200 or generic 400/500. Do not expose arbitrary internal data.
- Keep both Swagger documents consistent with actual HTTP behavior. Update shared error schema, error catalog (`x-error-catalog`), per-operation error codes (`x-error-codes`), statuses, headers, required/nullable metadata and examples as applicable. Do not document the removed `errors` property. Add regression tests for both modules, success casing, both input casings, localized messages, validation paths, normalized errors and relevant middleware failures.
- Before committing, review the full diff against this contract and `dev-docs/framework/web-api/customer-api-foundation.md`. The approved migration removes legacy error compatibility and PascalCase success responses only; it does not authorize future unrelated breaking changes. Do not add SDK generation unless explicitly requested.

## Architecture

| Project | Responsibility |
|---|---|
| `src/BonakMarket` | Base library: caching, collections, IO, routing, engine, utilities |
| `src/BonakMarket.Core` | Domain layer: catalog, checkout, content, platform. Entry point `CoreStarter.cs` |
| `src/BonakMarket.Web` | ASP.NET Core front-end app: controllers, views, areas, `wwwroot`, `Program.cs` |
| `src/BonakMarket.Web.Common` | Shared web infrastructure: bootstrapping, MVC components, Razor helpers, bundling, theming |
| `src/BonakMarket.Data` | Database provider packages (SQL Server, MySQL, PostgreSQL, SQLite) |
| `src/BonakMarket.Modules` | Optional feature modules (payment, shipping, auth, export, …) |
| `src/BonakMarket.Build` | Central MSBuild properties and targets used by all projects |
| `test` | `BonakMarket.Tests`, `BonakMarket.Core.Tests`, `BonakMarket.Web.Tests`, `BonakMarket.Test.Common` |

Architecture follows Domain-Driven Design. See
`dev-docs/getting-started/architecture-overview.md` and
`dev-docs/getting-started/source-code-organization.md`.

## Tech stack

- **.NET 10 / C#**, **ASP.NET Core 10**, **EF Core 10** (`net10.0`, set centrally in
  `src/BonakMarket.Build/BonakMarket.Common.props`)
- **Nuke** for build automation (`build.cmd` / `build.ps1` / `build.sh`)
- Bootstrap (4/5 hybrid), native embedded Dart Sass, jQuery, Select2, Vue.js
- DotLiquid (Liquid) for email and content templates
- Docker / Docker Compose for app and database containers

## Where to look things up

| Topic | Read first |
|---|---|
| Dependency injection | `dev-docs/getting-started/dependency-injection.md`, `dev-docs/advanced/di-best-practices.md` |
| Data access & domain | `dev-docs/getting-started/data-access.md`, `dev-docs/getting-started/domain.md` |
| Database migrations | `dev-docs/framework/platform/database-migrations.md` |
| Modules & providers | `dev-docs/framework/platform/modularity-and-providers.md` |
| Building a module | `dev-docs/compose/modules/getting-started-with-modules.md` |
| Packaging & deploying a module | `dev-docs/compose/modules/deploying-modules.md` |
| Localization | `dev-docs/framework/content/localization.md` |
| Hooks & events | `dev-docs/framework/platform/hooks.md`, `dev-docs/framework/platform/events.md` |
| Caching & output cache | `dev-docs/framework/platform/caching.md`, `dev-docs/framework/platform/output-cache.md` |
| Security & permissions | `dev-docs/framework/platform/security.md` |
| Import / Export | `dev-docs/framework/platform/import.md`, `dev-docs/framework/platform/export.md` |
| Widgets & Page Builder | `dev-docs/framework/content/widgets.md`, `dev-docs/framework/content/page-builder-and-blocks.md` |
| Theming & bundling | `dev-docs/compose/theming/`, `dev-docs/compose/theming/asset-bundling.md` |
| Performance | `dev-docs/advanced/performance-guide.md` |
| Deployment & build | `dev-docs/getting-started/deployment-and-build.md`, `build/README.md` |
| Installation seed data | `src/BonakMarket.Web/App_Data/Seed/README.md` |
| Demo catalog (sample data) | `src/BonakMarket.Web/App_Data/Seed/CATALOG.md` |

## Coding conventions

`.editorconfig` is authoritative for formatting and is enforced by the IDE. The rules
that matter most:

- 4 spaces, CRLF, Allman braces (`csharp_new_line_before_open_brace = all`).
- `var` only when the type is apparent from the right-hand side; not for built-in types.
- PascalCase for types and non-field members, interfaces prefixed with `I`.
- Acronyms of two or more letters are fully capitalized, following BCL precedent
  (`IPAddress`, `HTTP`, `XML`) — not `IpAddress`.

### Line endings

- Preserve CRLF line endings in every modified text file unless `.gitattributes`
  explicitly marks the path with `eol=lf`.
- After editing, run `git ls-files --eol -- <modified-paths>` and verify that source
  files report `w/crlf`. `w/mixed` and unexpected `w/lf` are not allowed.
- If an editing tool changes line endings, normalize only the files touched by the
  task. Preserve their existing BOM and final-newline state, and do not reformat
  unrelated files.

Beyond formatting:

- **Nullability:** use file-level `#nullable enable` for interfaces and other contracts.
  Do not enable it in implementation classes, except utilities/tools. Never enable
  nullability in an existing implementation class without explicit user instruction.
  Avoid `!` except at clearly justified boundaries.
- **Async:** use `async`/`await`, suffix async methods with `Async`, never `.Result`
  or `.Wait()`.
- **DI:** constructor injection. No service locator.
- **Logging:** BonakMarket property-injects `ILogger`; use `public ILogger Logger { get; set; } = NullLogger.Instance;` instead of adding a logger constructor parameter.
- **Validation:** guard clauses for arguments; `ArgumentException` family for argument
  errors, domain-specific exceptions for domain errors.
- **Reuse existing utilities** before writing your own — e.g.
  `BonakMarket.Utilities.HashCodeCombiner` instead of an ad-hoc `GetHashCode`.

## Data and localization

- Schema changes are **FluentMigrator** migrations. EF Core migrations are not used.
- New or changed core and platform locale resources go into
  `src/BonakMarket.Core/Migrations/SmartDbContextDataSeeder.cs`.
  - Use the native fluent builder: `AddOrUpdate(key).Value(englishValue).Value("fa", persianValue)`.
    For hints, append `.Hint(englishHint).Hint("fa", persianHint)`. The neutral English
    value preserves the existing fallback semantics; the Persian value overrides it for fa cultures.
  - Do not use the legacy EN/DE overload for new or changed resources. Retain historical
    migrations and the compatibility overload until all existing callers are migrated.
  - Preserve resource keys and placeholders; maintain both English and Persian catalogs.
- Plugin locale resources are an exception: add or change them only in the plugin's
  `Localization/resources.en-us.xml` and `Localization/resources.fa-ir.xml` files under
  `src/BonakMarket.Modules/<Name>/`. Do not put plugin resources in `SmartDbContextDataSeeder.cs`.
  Define labels and `.Hint` entries as separate `LocaleResource` nodes in each XML file.
  Do not add German locale packs, installer assets or message templates.
- Every new admin model property must carry `[LocalizedDisplay]` with a resource key.
  Set the shared prefix once on the class and use `*` on each property, so the keys
  cannot drift apart:

  ```csharp
  [LocalizedDisplay("Plugins.Sms.Clickatell.Fields.")]
  public class ConfigurationModel : ModelBase
  {
      [LocalizedDisplay("*Enabled")]
      public bool Enabled { get; set; }
  }
  ```

  Each visible property needs both a `Fields.<Prop>` label and a `Fields.<Prop>.Hint`
  tooltip, in English *and* Persian.

## Client code

- Prefer Bootstrap utility classes; use Sass variables and mixins for theming.
- Keep JavaScript lean and prefer progressive enhancement.
- The asset pipeline is dynamic. Do not assume a static stylesheet `<link>` — CSS is
  generated at runtime. Reference generated asset manifests, pipeline helpers, or
  runtime-injected links instead.
- In development, module file providers resolve `Views` and `wwwroot` from the module's
  source directory, including resolved `-sym` targets (see `ModuleDescriptor.SourcePhysicalPath`).
  JavaScript, Sass and Razor source edits normally do not require a module rebuild.
  If changes are missing at runtime, check file-provider resolution and bundle caching
  before recommending a build. Stale copies under `BonakMarket.Web/Modules/` do not
  establish which files the running application serves.

### Admin icon kit

- For Hugeicons icons, when asked to add an icon to the Admin kit, register its existing library name unchanged.
- For Hugeicons icons, do not invent a concept alias or add a library mapping unless the user explicitly requests that mapping. Admin kit additions do not imply library-switching support.
- Do not add redundant Hugeicons identity mappings (for example, `layers-plus` to `layers-plus` or `transparency` to `transparency`).
- Exception: Admin icons from libraries other than Hugeicons require a library-qualified source mapping. Add or preserve that mapping without a separate mapping request, even when the concept and source names match (for example, `braces-asterisk` to `bi:braces-asterisk`). Do not replace the chosen icon with a Hugeicons substitute to avoid a mapping.
- An explicitly requested mapping applies only to that icon; it does not authorize mapping other Admin kit additions.

### Public icon kit

- The Admin kit restrictions above do not apply to the Public kit.
- When the user names an icon for the Public kit, adding it to that kit and providing the corresponding library mappings are implicitly part of the request; do not require a separate mapping instruction.
- Public kit icons must use library-independent concepts so that the frontend icon library can be switched. Preserve the intended visual meaning when choosing mappings.

## Modules

A module lives in `src/BonakMarket.Modules/<Name>` and contains at minimum a
`module.json`, a `Module.cs`, a `Startup.cs`, and its `Providers`, `Controllers`,
`Models`, `Views`, `Localization` and `wwwroot` folders. Copy the structure and naming
of the blueprint rather than inventing a new layout.

| Module type | Must implement | Blueprint |
|---|---|---|
| Payment | `IPaymentMethod` | `src/BonakMarket.Modules/BonakMarket.PayPal` |
| Shipping | `IShippingRateComputationMethod` | `src/BonakMarket.Modules/BonakMarket.Shipping` |
| Authentication | `IExternalAuthenticationMethod` | `src/BonakMarket.Modules/BonakMarket.Facebook.Auth` |
| Export | `ExportProviderBase` / `IExportProvider` | `src/BonakMarket.Modules/BonakMarket.Google.MerchantCenter` |

Without the required interface the host will not recognize the assembly as a valid
module of that type.

## Build and test

```bash
dotnet build BonakMarket.sln -c Release
dotnet test  BonakMarket.sln -c Release --logger trx
dotnet publish src/BonakMarket.Web/BonakMarket.Web.csproj -c Release -o ./publish
```

Building the solution detects every module in `src/BonakMarket.Modules/`, compiles it,
and copies the result into `src/BonakMarket.Web/Modules/` — the directory the runtime
loads modules from. It is build output: irrelevant during development, safe to delete at
any time, and **never** a place to edit files.

### Nuke

`build.cmd` (Windows) and `build.sh` (Linux/macOS) at the repository root run the Nuke
build, defined in `src/BonakMarket.Build/BonakMarket.Build/Build.cs`. Its default solution
is `BonakMarket.sln` (`.nuke/parameters.json`).

Targets: `Clean`, `Restore`, `Compile`, `Test`, `Deploy`, `Zip`, `GenerateSbom`.
Configurations: `Debug`, `DebugNoRazorCompile`, `Release`.

```bash
build --target Compile --configuration DebugNoRazorCompile
build --target Deploy  --configuration Release --runtime win-x64
```

`DebugNoRazorCompile` skips Razor compilation and is noticeably faster for iterating on
non-view code. `Deploy` publishes a **self-contained** build of `BonakMarket.Web` to
`build/artifacts/Community.{Version}.{Runtime}/` and triggers `Zip` and `GenerateSbom`.

The ready-made wrappers in `build/` are one-liners around the same command:

| Script | Purpose |
|---|---|
| `build/build.{win-x64,linux-x64,linux-arm64,osx-x64}.cmd` | Self-contained release build for that runtime |
| `build/dockerize.{linux,windows}[.nobuild].sh` | Build a Docker image; `.nobuild` reuses an existing artifact |
| `build/compose.{mysql,sqlserver,postgres}.sh` | Compose app plus database container |
| `build/create-bom-cyclonedx.bat` | CycloneDX SBOM |

Details in `build/README.md`. On CI, set `MSBUILDTERMINALLOGGER=off` to avoid
`InternalLoggerException` on .NET CI images.

> Working inside the private `BonakMarket.Full` workspace? Build
> `BonakMarket.Full-sym.sln` instead, and follow `../AGENTS.md` for the rules that
> apply there.

## Known design decisions

Do not "fix" these; they are deliberate:

- `Multimap<TKey, TValue>`: the indexer auto-creates and stores a value collection for
  missing keys. This is a convenience that removes repetitive code. Improve around it,
  never remove it. `TValue` is treated as nullable under NRT.
- `LazyMultimap<T>` is only ever used scoped and never shared, so it does not need to
  be thread-safe. Prefer lightweight changes over heavy locking.
- AI model metadata levels are `0 = Instant`, `1 = Balanced`, `2 = Deep Reasoning`.
  Favour common, cost-efficient text-generation models and keep at least one preferred
  level-0 model listed. Never mark a level-2 model as preferred. Keep retired models as `deprecated` entries with an `alias` pointing to a current, non-deprecated replacement, so stored settings keep working; aliases are not resolved transitively. Remove IDs that never existed or only served as moving pointers (e.g. `*-latest`). When reasoning about what a model can actually do, trust the vendor's official API documentation over this local metadata.
