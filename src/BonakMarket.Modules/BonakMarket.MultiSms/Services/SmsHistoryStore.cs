using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BonakMarket.Core.Data;
using BonakMarket.Core.Messaging;
using BonakMarket.MultiSms.Configuration;
using BonakMarket.MultiSms.Domain;

namespace BonakMarket.MultiSms.Services;

/// <summary>
/// Best-effort operational history around the transport. A database logging failure
/// must never trigger a second SMS or conceal a successful provider acknowledgement.
/// Only an opt-in, short-lived encrypted OTP code may be captured; never the OTP message body.
/// </summary>
public sealed class SmsHistoryStore : ISmsHistoryWriter
{
    private readonly SmartDbContext _db;
    private readonly IDbContextFactory<SmartDbContext> _dbFactory;
    private readonly ILogger<SmsHistoryStore> _logger;
    private readonly OtpHistoryProtection _otpHistory;
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(6);
    private const int CleanupBatchSize = 250;
    private static long _lastCleanupUtcTicks;

    public SmsHistoryStore(SmartDbContext db, IDbContextFactory<SmartDbContext> dbFactory,
        ILogger<SmsHistoryStore> logger, OtpHistoryProtection otpHistory)
    {
        _db = db;
        _dbFactory = dbFactory;
        _logger = logger;
        _otpHistory = otpHistory;
    }

    /// <summary>
    /// A pure, testable privacy boundary: OTP and manual tests are never
    /// copied to long-lived history, even with ordinary message storage on.
    /// </summary>
    public static SmsMessage CreateMessageMetadata(SmsSendRequest request, SmsGatewaySettings settings)
        => new()
        {
            Phone = request.PhoneNumber,
            Kind = request.Kind.ToString(),
            DeliveryMode = request.EffectiveDeliveryMode.ToString(),
            TemplateKey = request.EffectiveDeliveryMode == SmsDeliveryMode.Template ? request.TemplateKey : null,
            Status = "Pending",
            Body = request.Kind == SmsMessageKind.General && request.EffectiveDeliveryMode == SmsDeliveryMode.FreeText && settings.StoreNonOtpMessageBody
                ? request.Text : null,
            CreatedOnUtc = DateTime.UtcNow
        };

    public async Task<SmsMessage> BeginAsync(
        SmsSendRequest request, SmsGatewaySettings settings, CancellationToken ct)
    {
        if (!settings.HistoryEnabled) return null;

        var message = CreateMessageMetadata(request, settings);
        if (request.Kind == SmsMessageKind.Otp)
        {
            // The existing Body column holds only protected short-lived code data for OTP.
            try { message.Body = _otpHistory.Capture(request, settings); }
            catch (System.Security.Cryptography.CryptographicException)
            {
                _logger.LogWarning("OTP history protection failed; code capture skipped.");
            }
        }

        try
        {
            using var ambient = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            db.Set<SmsMessage>().Add(message);
            await db.SaveChangesAsync(ct);
            ambient.Complete();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("SMS history could not be started; provider send will continue.");
            return null;
        }

        await PruneIfDueAsync(settings.HistoryRetentionDays);
        return message;
    }

    public async Task RecordAttemptAsync(
        SmsMessage message, string provider, string method, string status, string messageId,
        string errorCategory, DateTime startedOnUtc, int durationMs, CancellationToken ct)
    {
        if (message is null) return;

        var attempt = new SmsSendAttempt
        {
            SmsMessageId = message.Id,
            Provider = provider,
            Method = method,
            Status = status,
            ProviderMessageId = messageId,
            ErrorCategory = errorCategory,
            StartedOnUtc = startedOnUtc,
            DurationMs = Math.Max(0, durationMs)
        };

        try
        {
            using var ambient = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            var persisted = await db.Set<SmsMessage>().SingleOrDefaultAsync(x => x.Id == message.Id, ct);
            if (persisted == null)
            {
                return;
            }

            persisted.AttemptCount++;
            persisted.Provider = provider;
            persisted.ProviderMessageId = messageId;
            persisted.Status = status;
            persisted.FinishedOnUtc = DateTime.UtcNow;
            db.Set<SmsSendAttempt>().Add(attempt);
            await db.SaveChangesAsync(ct);
            ambient.Complete();

            // The caller retains detached metadata across safe provider failover.
            message.AttemptCount = persisted.AttemptCount;
            message.Provider = persisted.Provider;
            message.ProviderMessageId = persisted.ProviderMessageId;
            message.Status = persisted.Status;
            message.FinishedOnUtc = persisted.FinishedOnUtc;
        }
        catch (Exception)
        {
            // The independent context is disposed; no failed history writes can
            // leak into the caller's business transaction or next provider attempt.
            _logger.LogWarning("SMS attempt history could not be saved; provider result is unchanged.");
        }
    }

    /// <summary>
    /// Request-triggered, bounded cleanup: no separate scheduler or dependency.
    /// Runs at most once per six hours per process, deleting up to 250 old rows.
    /// </summary>
    private async Task PruneIfDueAsync(int retentionDays)
    {
        if (!TryStartCleanup()) return;

        try
        {
            using var ambient = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
            await using var db = await _dbFactory.CreateDbContextAsync();
            var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(retentionDays, 1, 3650));
            var expiredIds = await db.Set<SmsMessage>().AsNoTracking()
                .Where(x => x.CreatedOnUtc < cutoff)
                .OrderBy(x => x.CreatedOnUtc)
                .Take(CleanupBatchSize).Select(x => x.Id).ToArrayAsync();
            if (expiredIds.Length == 0) return;

            await db.Set<SmsSendAttempt>()
                .Where(x => expiredIds.Contains(x.SmsMessageId))
                .ExecuteDeleteAsync();
            await db.Set<SmsMessage>()
                .Where(x => expiredIds.Contains(x.Id))
                .ExecuteDeleteAsync();
            ambient.Complete();
        }
        catch (Exception)
        {
            _logger.LogWarning("Automatic SMS history retention cleanup failed.");
        }
    }

    private static bool TryStartCleanup()
    {
        var ticks = DateTime.UtcNow.Ticks;
        var previous = Interlocked.Read(ref _lastCleanupUtcTicks);
        return ticks - previous >= CleanupInterval.Ticks &&
            Interlocked.CompareExchange(ref _lastCleanupUtcTicks, ticks, previous) == previous;
    }

    public async Task<SmsHistoryModelData> SearchAsync(
        string phone, string kind, string status, int page, int pageSize, CancellationToken ct)
    {
        var q = _db.Set<SmsMessage>().AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(phone))
        {
            // OTP calls store canonical +98; manual test calls may store local 09.
            // An exact-match search covers both without scanning message bodies.
            var canonical = SmsPhoneNormalizer.Normalize(phone) ?? phone;
            var local = SmsPhoneNormalizer.ToProviderPhone(canonical);
            q = q.Where(x => x.Phone == canonical || x.Phone == local);
        }
        if (!string.IsNullOrWhiteSpace(kind)) q = q.Where(x => x.Kind == kind);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);

        var count = await q.CountAsync(ct);
        var items = await q.OrderByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new SmsHistoryModelData(items, count);
    }

    public string GetOtpCode(SmsMessage message, SmsGatewaySettings settings, bool development)
        => _otpHistory.Reveal(message, settings, development, DateTime.UtcNow);

    public Task<SmsMessage> FindAsync(int id, CancellationToken ct)
        => _db.Set<SmsMessage>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task<IReadOnlyList<SmsSendAttempt>> AttemptsAsync(int messageId, CancellationToken ct)
        => await _db.Set<SmsSendAttempt>().AsNoTracking()
            .Where(x => x.SmsMessageId == messageId).OrderBy(x => x.Id).ToListAsync(ct);
}
