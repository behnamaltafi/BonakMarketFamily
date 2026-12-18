# Reconciliation review corrections

| Finding | Native/module reuse | Verification |
| --- | --- | --- |
| P1: renewal scheduling | SearchReconciliationSchedule, durable generation sweep times, existing lease/cursor and readiness bounds. Earlier due time uses prior duration; impossible window retains interval and SQL fallback. | Schedule tests, real workload and restart tests pending |
| P2: progress | SearchGenerationStore matching cohort evidence; existing cursor range estimate; no fabricated 100% on cursor reset. | Admin progress tests, Razor/browser pending |
| P2: status and publication | SearchAdminDashboardModel retry/lease/role state and SearchPublicationStore exact SQL evidence predicate; two-second advisory inspection. Existing permission and actual Alias mutation checks remain unchanged. | Admin status tests, SQL integration/authorization pending |
| P2: resource upgrade | Core ModulesInitializer.TryRefreshLocaleResources + XmlResourceManager.CreateModuleResourcesHasher; Module.props copies XML. Native mechanism already implements upgrade, so document/test it rather than duplicate or change Core. | Compare resource keys; deploy/restart smoke test pending |

Scope: only Elasticsearch module, its tests and docs. No new features, schema changes, migration execution, Core edits, manual reconciliation, exact time-of-day scheduling or auto-refresh. Static pre-commit review; runtime build/test/deployment not performed. Evidence freshness remains independent of percent completion. If renewal duration varies, fallback may occur; no safety check was weakened.
