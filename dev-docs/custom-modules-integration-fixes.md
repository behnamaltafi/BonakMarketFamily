# Custom module integration fixes

Follow-up to PR #53, based on 1be368cffeff0c1703f9170245d942d2fb94cc09. Scope explicitly approved: seven integration findings. Keep refactor branch unchanged; no schema migration, API input/output shape changes, CI modifications, database writes or provider calls. No build/test execution per user direction.

## Phase 1 — OData permission and messaging monitor

Native reuse audit (read AGENTS.md, security.md, native-reuse-audit.md and Messaging README):
| Requirement | Native source | Decision and gap | Verification |
| --- | --- | --- | --- |
| Language PATCH authorization | WebApi/Controllers/Localization/LanguagesController.cs; native Permission attribute; PUT already uses Configuration.Language.Update | Correct copied Category.Update permission; no route/body changes | Review native ACL with language-only and category-only roles in staging. |
| Count truly claimable messages | Messaging/Tasks/MessagingWorker.cs, ProcessingOptions.From, MessageClaimStore and QueueQueries; MessagingAdminController loads global settings | Reuse exact claim eligibility including enabled queue, retry and partition ordering; keep waiting counts independent of pause | DashboardDueCountRespectsPartitionOrderingRetryAndPause in existing opt-in SQL fixture; not run. |

Native German mutation policy is a separate finding; not changed by the permission fix. Dashboard DueMessages is a snapshot, not a promise of immediate claims while the worker is down. No change to scheduling or message delivery.
