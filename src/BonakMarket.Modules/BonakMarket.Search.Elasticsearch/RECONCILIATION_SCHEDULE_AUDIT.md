# Configurable reconciliation interval

## Native Reuse Audit

| Requirement | Existing source / symbol | Decision and gap | Verification |
| --- | --- | --- | --- |
| Configure interval and evidence age | Configuration/ElasticsearchSearchSettings.cs; existing ISettingFactory, Admin/SearchAdminService.cs, Controllers/ElasticsearchAdminController.cs / Configure | Extend native global settings and protected form. Keep save-disarms-routing behavior. No schema or appsettings requirement. | SearchReconciliationScheduleTests, native setting persistence test pending |
| Avoid continuous sweeps | Tasks/SearchIndexBuildTask.cs / Run; Indexing/Rebuild/SearchGenerationStore.cs and SearchBuildStore.cs; Indexing/Synchronization/SearchIncrementalCoordinator.cs | Keep existing minute task, SQL lease, retries, durable cursor and cohort. Delay only a new sweep after acknowledged EOF. Continue dirty processing, including empty acknowledgements for the existing batch-age gate. | Interval, missing/changed cohort, publication/capture fence unit tests; restart/concurrent-worker integration pending |
| Preserve readiness | Search/Storefront/ActiveGenerationReadiness.cs; Indexing/Rebuild/SearchPublicationStore.cs; Configuration/SearchProcessingPolicy.cs; CaptureCoverageGate | Preserve all epoch, version, backlog, alias and capture checks and two-minute batch bound. Read a separately configurable finite sweep-start age under the existing SQL snapshot. Missing config preserves the three-hour bound; invalid settings fail closed. | Integration/SQL translation, expiry and alias fallback tests pending |
| Show next due time | existing dashboard read model, task and generation evidence | Reuse due calculation with advisory read-only snapshot; no polling or new ES calls. | UI rendering/RTL and real-provider tests pending |

Default period is one hour after successful completion; default evidence age remains three hours. Admin can opt into longer evidence age; this changes operational tolerance for uncovered drift and must be validated against the workload. Exact clock-time scheduling and a manual request action are not implemented by this interval change. First sweep, invalidated generation/coverage, or incompatible cohort bypass the interval. An existing positive cursor resumes without waiting. A due timestamp is advisory; lease/retry/task enablement may delay actual start.

No change to Core, public HTTP contract, database schema, existing permissions or deployment gates. No build, Razor compilation, migrations, real-provider tests, or production operations executed. Static review only; retain draft status until verification, especially idle heartbeat, long sweeps, restart, coverage epoch changes, rollback and fallback under expiry.
