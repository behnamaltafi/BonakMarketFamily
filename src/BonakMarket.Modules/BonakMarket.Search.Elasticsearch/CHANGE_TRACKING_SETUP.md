# SQL Server Change Tracking — DBA deployment and recovery

Status: approved source implementation, not deployed or certified. No database
commands were executed by the author. Apply only to a disposable staging
database first. Read CHANGE_TRACKING_DESIGN.md and RELEASE_REVIEW.md.

## 1. Verify the target

Use the actual application database and its deployment principal. Obtain a
backup and restore test. Stop/fence all old application instances that could
route customer searches or mutate managed aliases. Keep customer routing off.
The following is read-only inspection, not an assumption that the production
schema is dbo.

```sql
SELECT DB_NAME() AS DatabaseName, snapshot_isolation_state_desc
FROM sys.databases WHERE database_id = DB_ID();

SELECT database_id, retention_period, retention_period_units_desc,
       is_auto_cleanup_on
FROM sys.change_tracking_databases WHERE database_id = DB_ID();

SELECT s.name AS SchemaName, t.name AS TableName,
       c.name AS PrimaryKeyColumn, ty.name AS KeyType,
       ic.key_ordinal, ct.begin_version, ct.min_valid_version
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
LEFT JOIN sys.indexes i ON i.object_id = t.object_id AND i.is_primary_key = 1
LEFT JOIN sys.index_columns ic ON ic.object_id = i.object_id
    AND ic.index_id = i.index_id AND ic.key_ordinal > 0
LEFT JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
LEFT JOIN sys.types ty ON ty.user_type_id = c.user_type_id
LEFT JOIN sys.change_tracking_tables ct ON ct.object_id = t.object_id
WHERE t.name IN (N'Product', N'Product_Category_Mapping',
    N'Product_Manufacturer_Mapping', N'LocalizedProperty', N'StoreMapping')
ORDER BY s.name, t.name, ic.key_ordinal;
```

Verify exactly the five authoritative tables and single mapped int PK per
table against the deployed EF model. The two mapping table names are explicit
in native source; the others are expected names, not inspected production
metadata. Resolve any duplicate schema/name ambiguity with the DBA. The
runtime reader uses fixed model-derived, quoted identifiers, checks that
the qualified and EF object names resolve to the same table, and refuses
unexpected keys. Verify no source table is split across an incompatible
mapping or accessed through an unsupported synonym. Check existing CT settings
and other CT consumers; do not overwrite their retention or disable their
tracking. SQL Server must support snapshot isolation.

## 2. Apply only reviewed database changes

The application migration `20261217150000_SourceCapture.cs` creates the two
provider-owned tables. `20261217160000_CaptureWindowPaging.cs` adds four
resumable-window columns to SearchCaptureCheckpoint. `20261217170000_ProjectionFence.cs`
and `20261217171000_ProductColumnMask.cs` add the durable fence and mask carryover
flags. Fence old instances and
upgrade all hosts before enabling capture; an older binary cannot interpret
open windows. Use the existing module FluentMigrator lifecycle. None of these
migrations enables CT, changes native source tables, or executes the following DDL.

For DBA review only: replace the database, schemas and principal below with
the actual verified identifiers. These are examples, not a copy-paste
production script. If a setting/table is already enabled, omit its
enable statement and preserve the existing policy unless a separate review
requires changes. Coordinate long-running transactions and the maintenance
window; do not use forced connection termination or change RCSI.

```sql
-- Database-level prerequisites: run in an approved maintenance window.
ALTER DATABASE [VerifiedDatabase] SET ALLOW_SNAPSHOT_ISOLATION ON;
ALTER DATABASE [VerifiedDatabase]
    SET CHANGE_TRACKING = ON (CHANGE_RETENTION = 7 DAYS, AUTO_CLEANUP = ON);

-- Run in the verified database; dbo below is an example only.
USE [VerifiedDatabase];
-- Optional indexed-column optimization for a newly enabled Product table.
ALTER TABLE [dbo].[Product] ENABLE CHANGE_TRACKING WITH (TRACK_COLUMNS_UPDATED = ON);
ALTER TABLE [dbo].[Product_Category_Mapping] ENABLE CHANGE_TRACKING WITH (TRACK_COLUMNS_UPDATED = OFF);
ALTER TABLE [dbo].[Product_Manufacturer_Mapping] ENABLE CHANGE_TRACKING WITH (TRACK_COLUMNS_UPDATED = OFF);
ALTER TABLE [dbo].[LocalizedProperty] ENABLE CHANGE_TRACKING WITH (TRACK_COLUMNS_UPDATED = OFF);
ALTER TABLE [dbo].[StoreMapping] ENABLE CHANGE_TRACKING WITH (TRACK_COLUMNS_UPDATED = OFF);

-- Least privilege for the verified runtime database principal.
-- Existing native SELECT grants must cover the source tables and keys.
GRANT VIEW CHANGE TRACKING ON OBJECT::[dbo].[Product] TO [VerifiedAppPrincipal];
GRANT VIEW CHANGE TRACKING ON OBJECT::[dbo].[Product_Category_Mapping] TO [VerifiedAppPrincipal];
GRANT VIEW CHANGE TRACKING ON OBJECT::[dbo].[Product_Manufacturer_Mapping] TO [VerifiedAppPrincipal];
GRANT VIEW CHANGE TRACKING ON OBJECT::[dbo].[LocalizedProperty] TO [VerifiedAppPrincipal];
GRANT VIEW CHANGE TRACKING ON OBJECT::[dbo].[StoreMapping] TO [VerifiedAppPrincipal];
```

If Product is already tracked with column tracking OFF, keep it OFF until a
reviewed DBA change and a fresh coverage epoch; correctness does not depend on
column masks. Unknown, null or unsafe masks stage work conservatively. Do not
assume unsupported source operations (including legacy UPDATETEXT) are covered;
verify actual writer behavior. TRUNCATE, reset and retention loss require recovery.

Seven days is provisional. Confirm retention against downtime, backup,
cleanup and workload; monitor version store, transaction log and CT overhead.
The application principal needs normal native SELECT and module metadata/queue
DML, but no new ALTER rights. Do not enable CT on the two new module tables or
SearchIndexWork; otherwise the capture writes themselves can advance the
source version indefinitely. Other tracked tables can also advance the
database-wide version. Existing settings should be preserved, not disabled
to force the search gate open.

## 3. Configure a new operational epoch

All application instances must use the same stable namespace, connection
and epoch. Do not hot-reload or roll between different values. A source
restore, CT reset, table recreation, namespace or incompatible projection
change requires fencing old instances and a new epoch. Never reuse an epoch
or reset the Elasticsearch external version counter.

Environment configuration (example values, generate a fresh GUID locally):

```text
BonakMarket__Search__Elasticsearch__CustomerRoutingAllowed=false
BonakMarket__Search__Elasticsearch__ChangeTrackingEnabled=true
BonakMarket__Search__Elasticsearch__CoverageEpoch=<fresh nonempty GUID>
```

Set the existing global ChangeCaptureEnabled, IncrementalProcessingEnabled
and ReconciliationEnabled policies and enable the native Elasticsearch index
build task only after prerequisites and the module migration pass. The
existing admin Start operation reserves a generation; capture requires a
coordinator row. When configured CT is unavailable or lagging, projection
work defers without spending its retry count. Deliberate CT-disabled maintenance
is supported with routing off; it invalidates the existing projection fence. Capture runs first in the existing incremental slot
with a cooperative 30-second budget. It never changes native CT settings.

Bootstrap enumerates up to eight pages of 500 eligible related rows per scheduler
tick, within the same cooperative 30-second capture slot. Maintain a quiet source until initialization is recorded; a CT version
change between bootstrap pages causes a terminal fault. This can require a
long maintenance window on large catalogs; measure on staging. Bootstrap
does not store unrelated row owners or catalog text. A full later sweep of
SQL and retained index identities is required even after bootstrap completes.
The dashboard displays configuration, initialized state, recorded CT version
and localized persisted failure. Initialization is not live readiness.

## 4. Validate capture and publication

The current implementation accepts 500 changed source rows per page, across
an arbitrarily large number of resumable pages, up to eight per tick within
the existing 30-second cooperative slot. Empty tables consume page slots.
Each window has a fixed upper source version; the lower committed version
does not advance until all five sources finish. Changes coalesced to newer
versions are deferred to a later window. Retention is rechecked against
the original lower version on every page. A prior source_window_overflow
fault may be retried from its unchanged checkpoint only if the original
source signature and retained history are still valid. No manual cursor
changes are needed. Real throughput is not yet measured.

A new or invalidated projection fence requires a later full sweep. Once
established, every actual source projection verifies the current closed CT
boundary in the same serializable transaction before and after the read.
Ordinary subsequent windows do not restart that sweep requirement. Product
column masks are used only when the previous window reached the live boundary;
a lagged window disables mask filtering in the following window to avoid
missing coalesced indexed changes. Continuous writes can still defer projection
and keep native fallback active. See FINALIZATION_AUDIT.md for current rules.

CT enumeration uses a short SQL snapshot; the serializable existing readiness
and publication transactions only probe the checkpoint and live CT metadata,
not CHANGETABLE. Checkpoint, owner updates and dirty revisions commit
atomically. Capture faults, missing prerequisites, invalid min-valid version,
changed table signature, checkpoint lag and incomplete later sweeps block
publication. Candidate before/after checks additionally pin epoch and captured
version. The selector is registered, but customer routing requires the
separate deployment release gate and explicit authorized admin activation.
Keep both off until RELEASE_CHECKLIST.md passes.

Use the existing admin readiness inspection, generation lifecycle and staged
integration tests. Verify real provider behavior and query plans, then compare
SQL/ES source state after direct edits, related reparent, deletes, rollback,
bulk imports, and active/previous synchronization. See the design verification
matrix; no test was executed by the author.

## 5. Disable or recover

Disable customer routing and fence all instances first. Set
ChangeTrackingEnabled=false consistently, restart/fence previous instances,
and leave native SQL search active. Preserve metadata, pending queue work,
publication intent and concrete indexes. Do not drop module tables or clear
the checkpoint. The gate intentionally blocks publication while capture is
disabled.

If reverting DBA changes, inventory other consumers first. Only remove the
VIEW CHANGE TRACKING grants or per-table CT settings introduced solely for
this feature, after an approved maintenance review. Example per-table reversal
syntax: ALTER TABLE [verified_schema].[verified_table] DISABLE CHANGE_TRACKING.
Disable database CT only if no remaining tracked tables/consumers need it.
Snapshot isolation may be used by other applications and must not be turned
off casually. No automatic rollback script is supplied.

For retention loss, source reset, invalid paging cursor, failed bootstrap, restore or
incompatible configuration, diagnose the cause and use a fresh epoch under
a quiet source after the necessary DBA changes. Never resume from a guessed
version, reset a rowversion or reuse an old epoch. Old owner rows are retained;
plan separately approved bounded cleanup of superseded epochs after validating
retention and all instances. Publication dispatch recovery follows
PUBLICATION_RECOVERY.md, not a SQL reset.
