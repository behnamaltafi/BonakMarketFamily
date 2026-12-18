# Admin progress follow-up (draft verification)

## Native Reuse Audit

| Requirement | Existing source / symbol | Decision and gap | Verification |
| --- | --- | --- | --- |
| Baseline progress | Models/SearchAdminDashboardModel.cs, Indexing/Rebuild/SearchBuildStore.cs / AdvancePageAsync | Extend read model; fixed high-water key and language offset give an estimate; completed state proves 100%. | SearchAdminProgressTests |
| Reconciliation progress | Indexing/Rebuild/BuildClaim.cs / ReconciliationCursor; Domain/SearchIndexGeneration.cs; Indexing/Synchronization/SearchReconciliationReader.cs | Reuse common versus retained cursors and durable sweep timestamps. Approximate using current SQL maximum product key; SQL/ES union and sparse keys prevent an exact percentage. No extra ES query or count. | SearchAdminProgressTests; SQL integration required |
| Dirty queue and worker status | Admin/SearchAdminService.cs / ReadDashboardAsync; native ITaskStore; Views/ElasticsearchAdmin/Index.cshtml | Reuse pending count, task time, retry and lease. Keep technical details and all existing protected forms. | Admin UI review and build required |
| Localization | Localization/resources.fa-ir.xml and resources.en-us.xml; existing T helper | Extend existing strings, no hardcoded localized UI. | Resource import / RTL and English rendering required |

No Core, public API, schema, scheduler or readiness changes. A separate scheduling change is needed because the existing three-hour sweep-start age gate, two-minute acknowledgement gate, publication epoch and capture coverage are mandatory for readiness. A simple delay in the worker would cause SQL fallback. Do not treat this dashboard change as the scheduling fix.

Static source review: same read-only admin permission and protected mutations, bounded existing generation metadata lookup and indexed product key maximum only when a sweep checkpoint exists; no new dependency or persistence. UI estimates never assert completed reconciliation from an ID ratio. Build, Razor compilation, provider integration and browser rendering have not been run.
