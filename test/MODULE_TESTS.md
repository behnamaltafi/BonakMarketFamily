# Module test organization

The dedicated projects below are registered under Tests in BonakMarket.sln.
The refactor moves existing source files, not test logic: original blob
identities and fully qualified test names are preserved. No test has been
deleted, duplicated as a runnable case, or rewritten.

| Project | Relocated source files (includes helpers) | Ownership |
|---|---:|---|
| BonakMarket.Messaging.Tests | 13 | Message validation, routing, identity, retry, health, notification administration/worker |
| BonakMarket.ERP.Tests | 17 | ERP policies, controller contracts, Varanegar HTTP contracts and fixtures |
| BonakMarket.Identity.Tests | 9 | Identity queries, token settings, onboarding, OTP and security filters |
| BonakMarket.MultiSms.Tests | 9 | SMS providers, routing, templates, history and diagnostics |
| BonakMarket.PaymentGateway.Tests | 10 | Gateway clients, credentials, attempts, policies and refunds |
| BonakMarket.StorefrontApi.Tests | 21 | Storefront catalog, cart, checkout and customer-facing API contracts |
| BonakMarket.Search.Elasticsearch.Tests | Existing dedicated project | Search provider, capture windows, release gate and opt-in SQL/ES fixtures |

## Run from repository root

```bash
dotnet test test/BonakMarket.Messaging.Tests -c Release
dotnet test test/BonakMarket.ERP.Tests -c Release
dotnet test test/BonakMarket.Identity.Tests -c Release
dotnet test test/BonakMarket.MultiSms.Tests -c Release
dotnet test test/BonakMarket.PaymentGateway.Tests -c Release
dotnet test test/BonakMarket.StorefrontApi.Tests -c Release
dotnet test test/BonakMarket.Search.Elasticsearch.Tests -c Release --filter "TestCategory!=Integration"
dotnet test test/BonakMarket.Core.Tests -c Release
```

To run all tests, including unchanged native projects, use
`dotnet test BonakMarket.sln -c Release`. Existing SQL integration fixtures
retain their opt-in connection guards and environment variables. Run them
only against dedicated test infrastructure, never production.

## Deliberately retained shared tests

- Core-owned business rules, native test fixtures and ServiceTestBase stay in
  Core.Tests.
- ErpSqlWorkflowTests, PardakhtNovinCoordinatorSqlTests and
  CustomerNotificationSqlServerTests rely on the existing native test host.
- LocalDeliverySqlServerTests and its fixture combine Messaging, Core and
  MultiSms; retain that integration boundary and its existing SQL guards.
- Shared customer API contracts, Swagger, payment handoff, mixed module tests
  and SQL catalog integration remain in Core.Tests.
- ErpCustomerTestData is shared source, linked into ERP.Tests; it contains no
  runnable test cases. No test project references another test project.

Do not remove Core.Tests module references while these shared cases still
require them. Extracting a common integration host is a separate refactor,
not a requirement for running independent module tests.

## Native reuse and review

| Requirement | Reused source | Decision | Verification |
|---|---|---|---|
| Independent discovery | BonakMarket.sln, existing Tests folder and three configurations | Register six SDK test projects | Verify Visual Studio discovery and build configuration |
| Existing framework | Core.Tests.csproj, BonakMarket.Common.props, Test.Common | Share existing NUnit/Moq/package versions via ModuleTests.props | Restore/build all projects |
| Test access | Existing ERP/PaymentGateway friend assemblies and module internal types | Add only the owning module test assembly name; preserve original friend access | Compile moved tests |
| Regression coverage | Existing test source blobs and namespaces | Relocate byte-for-byte; retain mixed tests and fixture guards | Compare rename diff; run module projects and remaining Core tests |
| Documentation | ERP and Messaging test runbooks | Update commands without changing integration prerequisites | Review actual discovered cases |

Static review: 79 source files detected as exact renames with zero content
changes; six projects, shared test props, solution registrations and
module-local friend-assembly metadata. No business logic, HTTP contracts,
native schemas, CI/CD or generated output modified. Build/test execution
and full runtime discovery remain unverified by the author.

This branch originally started independently from develop. The Elasticsearch
feature branch is now merged into it, including BonakMarket.Search.Elasticsearch
and BonakMarket.Search.Elasticsearch.Tests. The combined PR retains the search
release gates, opt-in integration fixtures and default-off customer routing.
See the Elasticsearch module RELEASE_CHECKLIST.md for its separate verification.
