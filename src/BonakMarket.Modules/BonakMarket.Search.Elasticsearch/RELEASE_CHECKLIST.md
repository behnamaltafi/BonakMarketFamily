# Elasticsearch product search — release handoff

Source implementation and provider regression fixtures are available. This is
not production sign-off. No build, test, database command, migration, ES call
or deployment has been run by the author. All unchecked items below are
release verification, not asserted results.

## 1. Build and regression tests (owner executes)

From repository root, with the repository's supported .NET SDK:

```bash
dotnet build src/BonakMarket.Modules/BonakMarket.Search.Elasticsearch/BonakMarket.Search.Elasticsearch.csproj -c Release
dotnet test test/BonakMarket.Search.Elasticsearch.Tests/BonakMarket.Search.Elasticsearch.Tests.csproj -c Release --filter "TestCategory!=Integration"
dotnet test test/BonakMarket.StorefrontApi.Tests/BonakMarket.StorefrontApi.Tests.csproj -c Release --filter FullyQualifiedName~StorefrontCandidateFallbackTests
```

- [ ] Release build, Razor, restore and the full relevant native regression suite pass.
- [ ] Explicit module build/package is included in deployment; no shared solution
  or CI change was made. Verify ModuleBuilder output, module.json, private Elastic
  dependencies, resources and views. Never edit generated module files.
- [ ] Upgrade an already installed module without reinstalling. Deploy both updated
  Localization/resources.*.xml files and restart. Native ModulesInitializer
  detects changed directory hashes and imports resources with updateTouchedResources
  false; verify new dashboard/settings labels in Persian and English and preserve
  user-customized translations. If the deployed files did not change, fix package
  contents; do not reset the index or uninstall the module to refresh translations.
- [ ] SQL-only module migrations apply on clean and upgraded disposable databases.
  Verify installation, restart, disable/enable and uninstall/reinstall; no-op
  Down methods and retained metadata are not a destructive downgrade procedure.

## 2. Real provider fixtures (opt-in, isolated environments only)

SQL fixture requires a disposable database named with BonakSearchTest_ prefix,
with CT and snapshot isolation already enabled. Set BONAKMARKET_SEARCH_TEST_SQL
to its connection string and BONAKMARKET_SEARCH_TEST_SQL_ALLOW_MUTATIONS=true.
The fixture creates and drops only its unique test table.

Elasticsearch fixture requires a disposable cluster, TLS, narrowly scoped
fixture-index credentials (bonak-products-fixture-*), and these environment
variables: BONAKMARKET_SEARCH_TEST_ES_ENDPOINT, BONAKMARKET_SEARCH_TEST_ES_API_KEY,
BONAKMARKET_SEARCH_TEST_ES_PROVISIONING_KEY, BONAKMARKET_SEARCH_TEST_ES_INDEXING_KEY,
optional BONAKMARKET_SEARCH_TEST_ES_CA_FINGERPRINT, and
BONAKMARKET_SEARCH_TEST_ES_ALLOW_MUTATIONS=true. Provisioning credentials must
permit creating/deleting only the isolated fixture index pattern. The fixture
does not modify production aliases or indexes. Keep all secrets outside Git.

```bash
dotnet test test/BonakMarket.Search.Elasticsearch.Tests/BonakMarket.Search.Elasticsearch.Tests.csproj -c Release --filter "TestCategory=Integration"
```

- [ ] Both opt-in fixtures actually execute and pass, rather than being skipped.
- [ ] Full application verification on disposable SQL/ES with actual native
  outbox, import and ERP writers, rollback, related reparent, new products,
  deletion, retention expiry, multi-page capture, stale leases and recovery.
- [ ] Customer API parity: absent/disabled/unready module, scoped ACL and store,
  language, stock, price, filters, facets, counts, pagination, sorting,
  unsupported terms, overflow, cancellation, provider and SQL fallback.
  Persian/Arabic normalization, half-space, exact SKU and synonym relevance.
- [ ] Admin permissions, anti-forgery, localization, explicit activation,
  settings disarm and safe disable. Validate real cluster alias publication,
  rollback and ambiguous dispatch recovery via PUBLICATION_RECOVERY.md.
- [ ] Measure SQL contention, source lag, queue drain, full sweep duration,
  candidate admission/fallback, ES refresh and API P50/P95/P99 under
  realistic catalog and simultaneous import/ERP load. No latency or
  availability target is certified by source inspection. Strict CT equality
  may cause prolonged native fallback during sustained writes.

## 3. Controlled rollout

- [ ] Complete CHANGE_TRACKING_SETUP.md with DBA-approved target metadata,
  retention, snapshot isolation, least privilege and five source tables.
  No module migration enables CT on native tables. Product column tracking ON
  is optional; OFF retains conservative dirty work.
- [ ] Fence previous binaries and use identical namespace, connection and
  fresh coverage epoch on all application hosts. Deploy with
  CustomerRoutingAllowed=false and native Enabled=false. Keep production
  secrets in trusted configuration, not Git or the admin form.
- [ ] Configure the existing three processing settings and native scheduler,
  reserve/start a generation, complete stable bootstrap, capture and baseline,
  then later full sweep and dirty/outbox/inbox drain. Inspect readiness.
- [ ] Publish with explicit authorized operation, verify actual aliases,
  complete post-publication sweep and confirm current readiness again.
- [ ] Only after recording passed verification, set deployment configuration
  BonakMarket__Search__Elasticsearch__CustomerRoutingAllowed=true consistently
  and use the explicit admin activation action (Configure and Operate
  permissions). Each request still checks live evidence and may use SQL.
- [ ] Monitor fallback rate, capture faults, leases, queue lag, sweep freshness
  and ES availability. To stop customer traffic immediately, close the
  deployment gate consistently and disable the native setting through admin;
  fence old instances. Do not remove indexes or reset counters to recover.

## 4. Incompatible language/schema changes: offline rotation only

The retained-generation cohort uses one compatible schema/language snapshot.
Do not attempt an online cross-schema rollback. Schedule a maintenance window,
record the old namespace, schema, aliases, versions and configuration; backup
and verify rollback prerequisites. Close customer routing and quiesce source
writers. Under the old namespace, drain native search outbox/inbox and dirty
work, investigate terminal failures, and resolve outstanding publication
intent. Do not switch while old-namespace work remains unresolved.

Stop and fence all old application instances and alias-mutating workers.
Deploy the compatible new software/language configuration with a new,
isolated index namespace, fresh nonempty coverage epoch and matching
least-privilege keys. Preserve the old namespace/indexes and database
metadata; never reset an existing external version or reuse an epoch.
Repeat the complete bootstrap, baseline, sweep, publication and verification
procedure with routing off. Only then authorize customer routing.

Rollback to previous software/configuration is a separately verified offline
operation: quiesce and drain the new namespace first, fence hosts, verify old
schema/language compatibility and rebuild/catch up with a fresh epoch before
activating. Never assume old aliases still represent current catalog data.
No automatic destructive cleanup, rollback, or SQL reset is supplied.

## Release decision

NO-GO until the owner records actual build/test/staging/benchmark evidence.
Source scope is limited to the optional provider, the previously approved
Storefront bridge/fallback and dedicated tests. Core, ERP, IAM, Messaging,
native schema DDL, shared build/CI and generated outputs remain untouched.
