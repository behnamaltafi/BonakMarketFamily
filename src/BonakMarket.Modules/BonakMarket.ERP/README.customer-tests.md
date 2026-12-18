# ERP test and verification guide — phase 8

This phase reuses the repository's existing NUnit, Moq, ServiceTestBase,
SQL Server provider, FluentMigrator and ERP provider regression tests. No
new test dependency or production module outside ERP is introduced.
ERP provider and policy tests now reside in test/BonakMarket.ERP.Tests.
ErpSqlWorkflowTests and its specification remain in Core.Tests/ERP because
that fixture uses the existing native ServiceTestBase host. The shared
ErpCustomerTestData source is linked into the ERP test project.

## Run

From the repository root with .NET 10:

```powershell
dotnet build BonakMarket.sln -c Release
dotnet test test/BonakMarket.ERP.Tests/BonakMarket.ERP.Tests.csproj -c Release --logger trx
```

For local relational integration tests, use a dedicated local SQL Server
instance and a test login with CREATE DATABASE and DROP DATABASE permissions.
Never use a production server or credentials. Set BONAK_ERP_TEST_SQLSERVER
to the local instance connection string through your shell or secret store,
not a committed configuration file. Without this environment variable,
the SQL fixture is skipped. When configured, it refuses non-loopback hosts,
creates a random BonakErpTest_ database, uses no production database, and
attempts cleanup during teardown and failed setup. An abrupt process kill
can leave a disposable database behind; inspect and remove only that
specific generated test database. Two fixture modes use the native EF
fresh schema and native core schema upgraded with the actual ERP migrations.
The fake ERP provider and HTTP handler never contact the live server.

```powershell
dotnet test test/BonakMarket.Core.Tests/BonakMarket.Core.Tests.csproj -c Release --filter "FullyQualifiedName~BonakMarket.Core.Tests.ERP&TestCategory=ERP.SqlServer" --logger trx
```

## Verification matrix

| Requirement | Native source reused | Verification |
|---|---|---|
| Customer wire contract, lookup filters and paging, writes and no automatic POST replay | VaranegarODataClient, VaranegarCustomerProvider, ErpHttpClient and prior HTTP fake | VaranegarCustomerProviderTests |
| Retry eligibility/backoff, history, cancel and repeat protection | ErpCustomerRetryPolicy, ErpCustomerMappingService, native SQL application lock | ErpCustomerRetryPolicyTests, ErpSqlWorkflowTests |
| Transient profile suggestions and identity boundaries | ErpCustomerProfileProjector, native Customer/Guild, NationalCodeValidator and profile bridge | ErpCustomerProfileProjectorTests, ErpSqlWorkflowTests |
| Admin access, input guard, no-cache/antiforgery declarations | ErpCustomerMappingsController, native AdminController and permission service | ErpCustomerMappingsControllerTests (direct action tests, not full HTTP middleware tests) |
| Fresh/upgrade mapping constraints and durable creation | native ServiceTestBase/DbFactory, actual FluentMigrator ERP migration classes, real local SQL Server | ErpSqlWorkflowTests in both schema modes |
| Business scenarios | CustomerWorkflows.feature, corresponding Given/When/Then-named executable NUnit workflow tests | NUnit executes the workflows; the Gherkin file is a readable spec, not a bound Reqnroll feature |

## Review fixes
- Explicit EF mapping FK and filtered unique index now align fresh installations
  with the existing migration. No new migration is needed for correctly
  migrated installations; existing fresh installations from an earlier
  unmerged phase would need schema inspection before upgrade.
- Incomplete/contradictory write-result identities no longer become success;
  malformed identifiers in error results require review.
- Exclude native superadmin accounts as well as administrators from ERP mapping.
- Avoid attempting to save detached lookup/history records after a failed
  persistence operation. Durable interrupted state remains for recovery.

## Not verified
This branch was statically inspected only. The editing environment had no
dotnet SDK, no usable local SQL Server, and direct GitHub checkout was
unavailable. The 97 new declared NUnit cases (including 24 SQL cases across
two fixture modes) are not a test result. Build, actual test discovery,
migration execution, runtime behavior and coverage remain unverified.
The required >90% coverage target is a merge gate, not a measured value.
Collect ERP-specific coverage with your existing coverage tooling; this
phase does not install a coverage package or change CI.

Actual Varanegar staging login, OData filters, payload binding, upstream
ReferenceCode/idempotency and write-result semantics remain a separate
live-contract gate. The typed login contract is in independent PR #27;
the existing baseline authentication tests are preserved on this stack.
Full HTTP middleware/antiforgery integration, additional scheduled-task
concurrency/crash simulations and bound Reqnroll step definitions remain
future verification work. Keep customer writes disabled until staging
verification succeeds. No production data was changed.
