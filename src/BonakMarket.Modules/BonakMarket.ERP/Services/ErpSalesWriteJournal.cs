using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Common;
using BonakMarket.Core.Data;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Services;

/// <summary>Records durable intent before a single external submission. Does not authorize automatic replay.</summary>
public sealed class ErpSalesWriteJournal(SmartDbContext db, ErpProtectedMetadata metadata)
{
    private const string EvidenceKey = "BonakMarket.ERP.SalesEvidence.v1";
    private static readonly TimeSpan CompletionTimeout = TimeSpan.FromSeconds(10);

    internal void EnsureIndependentScope()
    {
        if (db.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null || db.ChangeTracker.HasChanges())
            throw new ErpIntegrationException("sales_write_requires_independent_scope");
    }

    // Caller holds the company application lock shared with route/configuration edits.
    internal async Task<ErpSalesWriteResult> ExecuteAsync(ErpConnection connection, ErpSalesWriteEvidence evidence,
        Func<CancellationToken, Task<ErpSalesWriteResult>> submit, CancellationToken ct)
    {
        var run = await ReserveAsync(connection, evidence, "Pending", ct);
        return await SubmitAsync(run.Id, evidence, submit, ct);
    }

    internal Task<ErpSyncRun> EnqueueAsync(ErpConnection connection, ErpSalesWriteEvidence evidence, CancellationToken ct)
        => ReserveAsync(connection, evidence, "Queued", ct);

    private async Task<ErpSyncRun> ReserveAsync(ErpConnection connection, ErpSalesWriteEvidence evidence, string status, CancellationToken ct)
    {
        EnsureIndependentScope();
        using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var run = await ReserveInTransactionAsync(connection, evidence, status, false, ct);
        await tx.CommitAsync(ct);
        return run;
    }

    // Inbox uses ReadCommitted; a SQL Server HOLDLOCK range read serializes reservations
    // with independent/manual reservations even across different company routes.
    // The caller owns the transaction and its commit. No external effect occurs here.
    internal async Task<ErpSyncRun> ReserveInTransactionAsync(ErpConnection connection, ErpSalesWriteEvidence evidence,
        string status, bool allowSamePayment, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction == null)
            throw new ErpIntegrationException("sales_reservation_transaction_required");
        var operation = evidence.Operation;
        var correlationId = evidence.CorrelationId;
        if (correlationId == Guid.Empty || evidence.CompanyCode != connection.CompanyCode || evidence.SourceCode != connection.SourceCode)
            throw new ErpIntegrationException("invalid_sales_correlation");

        var candidates = db.Set<ErpSyncRun>()
            .FromSqlInterpolated($"SELECT * FROM [ErpSyncRun] WITH (UPDLOCK, HOLDLOCK) WHERE [Operation] = {operation} AND [CorrelationId] = {correlationId}")
            .AsNoTracking();
        if (operation is not ("CreateOrder" or "CreateReceipt"))
            candidates = candidates.Where(x => db.Set<ErpConnection>().Any(c => c.Id == x.ConnectionId && c.CompanyCode == connection.CompanyCode));
        var existing = await candidates.Take(2).ToListAsync(ct);
        if (existing.Count != 0)
        {
            if (allowSamePayment && existing.Count == 1 && evidence.Payment != null && existing[0].ConnectionId == connection.Id)
            {
                var rows = await EvidenceRows(existing[0].Id).AsNoTracking().Take(2).ToListAsync(ct);
                if (rows.Count == 1)
                {
                    var saved = Parse(existing[0].Id, rows[0].Value);
                    if (saved.Payment == evidence.Payment && saved.CompanyCode == evidence.CompanyCode &&
                        saved.SourceCode == evidence.SourceCode && saved.LocalOrderId == evidence.LocalOrderId &&
                        saved.StoreId == evidence.StoreId && saved.RequestFingerprint == evidence.RequestFingerprint &&
                        saved.Dispatch == evidence.Dispatch)
                        return existing[0];
                }
            }
            throw new ErpIntegrationException("sales_write_already_attempted");
        }

        var run = new ErpSyncRun
        {
            ConnectionId = connection.Id,
            Operation = operation,
            CorrelationId = correlationId,
            Status = status,
            StartedUtc = DateTime.UtcNow
        };
        db.Set<ErpSyncRun>().Add(run);
        await db.SaveChangesAsync(ct);
        db.GenericAttributes.Add(new GenericAttribute
        {
            EntityId = run.Id,
            KeyGroup = nameof(ErpSyncRun),
            Key = EvidenceKey,
            StoreId = 0,
            Value = metadata.Protect(ErpProtectedMetadata.SalesPurpose, run.Id, evidence)
        });
        await db.SaveChangesAsync(ct);
        return run;
    }

    internal Task<ErpSalesWriteResult> SubmitQueuedAsync(int runId, ErpSalesWriteEvidence evidence,
        Func<CancellationToken, Task<ErpSalesWriteResult>> submit, CancellationToken ct)
        => ClaimAndSubmitAsync(runId, evidence, evidence, "CreateOrder", "Queued", submit, ct);

    internal Task<ErpSalesWriteResult> SubmitReceiptAsync(int runId, ErpSalesWriteEvidence evidence,
        ErpReceiptDispatchEvidence receipt, Func<CancellationToken, Task<ErpSalesWriteResult>> submit, CancellationToken ct)
    {
        if (evidence.Payment == null || evidence.Receipt != null || receipt == null)
            throw new ErpIntegrationException("erp_receipt_evidence_missing");
        return ClaimAndSubmitAsync(runId, evidence, evidence with { Receipt = receipt }, "CreateReceipt", "AwaitingInvoice", submit, ct);
    }

    private async Task<ErpSalesWriteResult> ClaimAndSubmitAsync(int runId, ErpSalesWriteEvidence evidence,
        ErpSalesWriteEvidence bound, string operation, string status,
        Func<CancellationToken, Task<ErpSalesWriteResult>> submit, CancellationToken ct)
    {
        EnsureIndependentScope();
        if (evidence.Dispatch == null || evidence.Operation != operation)
            throw new ErpIntegrationException("invalid_sales_evidence");
        using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            DetachEvidence(runId);
            var rows = await EvidenceRows(runId).Take(2).ToListAsync(ct);
            if (rows.Count != 1 || !MatchesEvidence(runId, rows[0].Value, evidence))
                throw new ErpIntegrationException("sales_evidence_changed");
            var affected = await db.Set<ErpSyncRun>().Where(x => x.Id == runId && x.Operation == operation &&
                x.Status == status && x.CorrelationId == evidence.CorrelationId && x.ConnectionId == evidence.Dispatch.ConnectionId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Pending"), ct);
            if (affected != 1)
                throw new ErpIntegrationException("sales_evidence_changed");
            rows[0].Value = metadata.Protect(ErpProtectedMetadata.SalesPurpose, runId, bound);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        return await SubmitAsync(runId, bound, submit, ct);
    }

    internal async Task SaveReceiptVerifiedAsync(int runId, ErpSalesWriteEvidence evidence, CancellationToken ct)
    {
        EnsureIndependentScope();
        using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        DetachEvidence(runId);
        var run = await db.Set<ErpSyncRun>().SingleAsync(x => x.Id == runId, ct);
        var attr = await EvidenceRows(runId).SingleAsync(ct);
        if (run.Operation != "CreateReceipt" || run.Status != "ReceiptReported" || evidence.Receipt == null ||
            !MatchesEvidence(runId, attr.Value, evidence))
            throw new ErpIntegrationException("sales_evidence_changed");
        attr.Value = metadata.Protect(ErpProtectedMetadata.SalesPurpose, runId, evidence with { VerifiedUtc = DateTime.UtcNow });
        MarkReconciled(run);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<ErpSalesWriteResult> SubmitAsync(int runId, ErpSalesWriteEvidence evidence,
        Func<CancellationToken, Task<ErpSalesWriteResult>> submit, CancellationToken ct)
    {
        try
        {
            var result = await submit(ct);
            using var finish = new CancellationTokenSource(CompletionTimeout);
            await FinishAsync(runId, evidence with { Documents = result.Documents },
                result.ReportedSuccess ? (evidence.Receipt != null ? "ReceiptReported" : "ReportedSuccess") : "ReviewRequired", result.ErrorCode, finish.Token);
            return result;
        }
        catch
        {
            // The request may have been accepted even when the response or local save failed.
            // A Pending row also blocks a replay if the database cannot be reached.
            DetachEvidence(runId);
            using var cleanup = new CancellationTokenSource(CompletionTimeout);
            try
            {
                await db.Set<ErpSyncRun>().Where(x => x.Id == runId && x.Status == "Pending")
                    .ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, "ReviewRequired")
                        .SetProperty(r => r.ErrorCode, "erp_write_outcome_unknown")
                        .SetProperty(r => r.FinishedUtc, (DateTime?)DateTime.UtcNow), cleanup.Token);
            }
            catch
            {
                // Preserve the durable Pending marker when cleanup cannot be persisted.
            }
            throw new ErpIntegrationException("erp_write_outcome_unknown");
        }
    }

    private IQueryable<GenericAttribute> EvidenceRows(int runId) => db.GenericAttributes.Where(x =>
        x.EntityId == runId && x.KeyGroup == nameof(ErpSyncRun) && x.Key == EvidenceKey && x.StoreId == 0);

    private void DetachEvidence(int runId)
    {
        foreach (var entry in db.ChangeTracker.Entries<ErpSyncRun>().Where(x => x.Entity.Id == runId).ToArray())
            entry.State = EntityState.Detached;
        foreach (var entry in db.ChangeTracker.Entries<GenericAttribute>().Where(x =>
            x.Entity.EntityId == runId && x.Entity.KeyGroup == nameof(ErpSyncRun) && x.Entity.Key == EvidenceKey).ToArray())
            entry.State = EntityState.Detached;
    }

    private async Task FinishAsync(int runId, ErpSalesWriteEvidence evidence, string status, string errorCode, CancellationToken ct)
    {
        DetachEvidence(runId);
        using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var run = await db.Set<ErpSyncRun>().SingleAsync(x => x.Id == runId, ct);
        var attribute = await EvidenceRows(runId).SingleAsync(ct);
        if (run.Status != "Pending")
            throw new ErpIntegrationException("sales_evidence_changed");
        run.Status = status;
        run.ErrorCode = errorCode;
        run.Rows = evidence.Documents.Count;
        run.FinishedUtc = DateTime.UtcNow;
        attribute.Value = metadata.Protect(ErpProtectedMetadata.SalesPurpose, runId, evidence);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private IQueryable<ErpSyncRun> Runs(string companyCode, string operation, Guid correlationId)
        => db.Set<ErpSyncRun>().AsNoTracking().Where(x => x.Operation == operation && x.CorrelationId == correlationId &&
            db.Set<ErpConnection>().Any(c => c.Id == x.ConnectionId && c.CompanyCode == companyCode));

    /// <summary>Return metadata for a known company and operation. No external response or PII is stored.</summary>
    public async Task<ErpSalesWriteStatus> GetStatusAsync(string companyCode, string operation, Guid correlationId, CancellationToken ct)
        => await Runs(companyCode, operation, correlationId)
            .Select(x => new ErpSalesWriteStatus(correlationId, x.Operation, x.Status, x.ErrorCode, x.StartedUtc, x.FinishedUtc))
            .SingleOrDefaultAsync(ct);

    /// <summary>Read exact source-bound evidence. Legacy, missing or ambiguous evidence cannot authorize reconciliation.</summary>
    public async Task<ErpSalesEvidenceResult> GetEvidenceAsync(string companyCode, string sourceCode, string operation, Guid correlationId, CancellationToken ct)
    {
        // Include legacy runs with no metadata in ambiguity detection.
        var rows = await (from run in Runs(companyCode, operation, correlationId)
            join attr in db.GenericAttributes.AsNoTracking().Where(x => x.KeyGroup == nameof(ErpSyncRun) && x.Key == EvidenceKey && x.StoreId == 0)
                on run.Id equals attr.EntityId into matches
            from attr in matches.DefaultIfEmpty()
            select new { Run = run, Value = attr == null ? null : attr.Value })
            .Take(2).ToListAsync(ct);
        if (rows.Count != 1 || string.IsNullOrEmpty(rows[0].Value))
            throw new ErpIntegrationException("sales_evidence_unavailable");
        var row = rows[0];
        var evidence = Parse(row.Run.Id, row.Value);
        if (evidence.CompanyCode != companyCode || evidence.SourceCode != sourceCode ||
            evidence.Operation != operation || evidence.CorrelationId != correlationId)
            throw new ErpIntegrationException("sales_evidence_source_mismatch");
        return new(new(correlationId, operation, row.Run.Status, row.Run.ErrorCode, row.Run.StartedUtc, row.Run.FinishedUtc), evidence);
    }

    // Called after read-back and only while holding the company lock. No HTTP inside the transaction.
    internal async Task SaveVerifiedAsync(ErpSalesWriteEvidence original, IReadOnlyList<ErpObservedInvoice> invoices, CancellationToken ct)
    {
        EnsureIndependentScope();
        using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var id = await Runs(original.CompanyCode, original.Operation, original.CorrelationId).Select(x => x.Id).SingleAsync(ct);
        DetachEvidence(id);
        var run = await db.Set<ErpSyncRun>().SingleAsync(x => x.Id == id, ct);
        var attr = await EvidenceRows(id).SingleAsync(ct);
        if (run.Status is not ("ReportedSuccess" or "Reconciled") ||
            !MatchesEvidence(id, attr.Value, original))
            throw new ErpIntegrationException("sales_evidence_changed");

        attr.Value = metadata.Protect(ErpProtectedMetadata.SalesPurpose, id, original with { Invoices = invoices, VerifiedUtc = DateTime.UtcNow });
        MarkReconciled(run);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private bool MatchesEvidence(int runId, string value, ErpSalesWriteEvidence expected)
        => string.Equals(JsonSerializer.Serialize(Parse(runId, value)), JsonSerializer.Serialize(expected), StringComparison.Ordinal);

    private static void MarkReconciled(ErpSyncRun run)
    {
        run.Status = "Reconciled";
        run.ErrorCode = null;
        run.FinishedUtc = DateTime.UtcNow;
    }

    private ErpSalesWriteEvidence Parse(int runId, string value)
    {
        try
        {
            var evidence = metadata.Read<ErpSalesWriteEvidence>(ErpProtectedMetadata.SalesPurpose, runId, value);
            if (evidence == null || evidence.CorrelationId == Guid.Empty || evidence.RequestFingerprint?.Length != 64 ||
                evidence.ExpectedQuantities == null || evidence.Documents == null || evidence.Invoices == null)
                throw new JsonException();
            return evidence;
        }
        catch (Exception ex) when (ex is JsonException or ErpIntegrationException)
        {
            throw new ErpIntegrationException("invalid_sales_evidence");
        }
    }
}
