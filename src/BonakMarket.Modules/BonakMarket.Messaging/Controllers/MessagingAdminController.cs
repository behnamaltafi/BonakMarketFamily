using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Collections;
using BonakMarket.Core;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Messaging;
using BonakMarket.Core.Security;
using BonakMarket.Messaging.Configuration;
using BonakMarket.Messaging.Models;
using BonakMarket.Messaging.Monitoring;
using BonakMarket.Messaging.Security;
using BonakMarket.Messaging.Services;
using BonakMarket.Web.Controllers;
using BonakMarket.Web.Models.DataGrid;
using BonakMarket.Web.Modelling.Settings;

namespace BonakMarket.Messaging.Controllers;

public sealed class MessagingAdminController(
    MessageAdminQueries queries, MessageAdminActions actions, ISettingFactory settings,
    IWorkContext workContext, IPermissionService permissions, MessagingWorkerHealth health) : AdminController
{
    [HttpGet, Permission(MessagingPermissions.Read)]
    public async Task<IActionResult> Index(CancellationToken ct, [FromServices] NotificationTaskStatusReader taskStatus)
    {
        ViewBag.CanConfigure = await permissions.AuthorizeAsync(MessagingPermissions.Configure);
        var model = await queries.DashboardAsync(await settings.LoadSettingsAsync<MessagingSettings>(0), ct);
        var snapshot = health.Snapshot(DateTime.UtcNow);
        model.WorkerState = snapshot.State;
        model.LastWorkerActivityUtc = snapshot.LastActivityUtc;
        model.LastSuccessfulTickUtc = snapshot.LastSuccessfulTickUtc;
        model.NotificationTasks = await taskStatus.ReadAsync(ct);
        return View(model);
    }

    [HttpGet, Permission(MessagingPermissions.Read)]
    public async Task<IActionResult> Health(CancellationToken ct)
    {
        var snapshot = health.Snapshot(DateTime.UtcNow);
        var model = await queries.DashboardAsync(await settings.LoadSettingsAsync<MessagingSettings>(0), ct);
        return Json(new
        {
            snapshot.State, snapshot.LastActivityUtc, snapshot.LastSuccessfulTickUtc,
            model.OutboxWaiting, model.InboxWaiting, model.ExpiredLeases, model.DueMessages,
            model.DeadLetter, model.RequiresReview, model.OldestWaitingUtc
        });
    }

    [HttpGet, Permission(MessagingPermissions.Read)]
    public async Task<IActionResult> Queue(bool inbox = false, bool deadLetter = false)
    {
        ViewBag.IsInbox = inbox;
        ViewBag.DeadLetter = deadLetter;
        await SetActionPermissionsAsync();
        return View(new MessageRowModel());
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(MessagingPermissions.Read)]
    public async Task<IActionResult> QueueData(GridCommand command, MessageFilterModel filter,
        bool inbox, bool deadLetter, CancellationToken ct)
    {
        if (command == null || filter == null || !ModelState.IsValid || filter.Search?.Length > 200 ||
            filter.Status is < 0 or > 6 || filter.StoreId is <= 0 ||
            filter.FromUtc > filter.ToUtc)
        {
            return BadRequest();
        }

        NormalizeGridCommand(command);

        ct.ThrowIfCancellationRequested();
        var page = await queries.Filter(inbox, deadLetter, filter)
            .ApplyGridCommand(command, false).ToPagedList(command).LoadAsync();
        foreach (var row in page)
        {
            row.DetailsUrl = Url.Action(nameof(Details), new { inbox, id = row.Id });
            row.StatusLabel = T("Plugins.Messaging.Status." + row.Status).Value;
        }

        return Json(new GridModel<MessageRowModel>(page) { Total = page.TotalCount });
    }

    [HttpGet, Permission(MessagingPermissions.Read)]
    public async Task<IActionResult> Details(bool inbox, int id, int page = 1, CancellationToken ct = default)
    {
        var model = await queries.DetailsAsync(inbox, id, Math.Clamp(page, 1, 100000), ct);
        if (model == null)
            return NotFound();

        await SetActionPermissionsAsync();
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(MessagingPermissions.Retry)]
    public Task<IActionResult> Retry(bool inbox, string ids, string reason, CancellationToken ct)
        => ChangeAsync(inbox, true, ids, reason, ct);

    [HttpPost, ValidateAntiForgeryToken, Permission(MessagingPermissions.Cancel)]
    public Task<IActionResult> Cancel(bool inbox, string ids, string reason, CancellationToken ct)
        => ChangeAsync(inbox, false, ids, reason, ct);

    [HttpGet, Permission(MessagingPermissions.Configure)]
    public async Task<IActionResult> Configure()
    {
        var value = await settings.LoadSettingsAsync<MessagingSettings>(0);
        return View(new MessagingConfigurationModel
        {
            OutboxProcessingEnabled = value.OutboxProcessingEnabled,
            InboxProcessingEnabled = value.InboxProcessingEnabled,
            OutboxBatchSize = value.OutboxBatchSize,
            InboxBatchSize = value.InboxBatchSize,
            PollingIntervalSeconds = value.PollingIntervalSeconds,
            MaxConcurrentHandlers = value.MaxConcurrentHandlers,
            LockDurationSeconds = value.LockDurationSeconds,
            HandlerTimeoutSeconds = value.HandlerTimeoutSeconds,
            EnableAutomaticRetry = value.EnableAutomaticRetry,
            EnablePartitionOrdering = value.EnablePartitionOrdering,
            CleanupEnabled = value.CleanupEnabled,
            CompletedRetentionDays = value.CompletedRetentionDays,
            CancelledRetentionDays = value.CancelledRetentionDays,
            AttemptHistoryRetentionDays = value.AttemptHistoryRetentionDays,
            CleanupBatchSize = value.CleanupBatchSize,
            StockNotificationBatchSize = value.StockNotificationBatchSize,
            ListNotificationBatchSize = value.ListNotificationBatchSize,
            NotificationPassSeconds = value.NotificationPassSeconds,
            ListNotificationDailyLimit = value.ListNotificationDailyLimit,
            ListNotificationCooldownHours = value.ListNotificationCooldownHours,
            ListNotificationCleanupEnabled = value.ListNotificationCleanupEnabled,
            ListNotificationRetentionDays = value.ListNotificationRetentionDays
        });
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(MessagingPermissions.Configure)]
    public async Task<IActionResult> Configure(MessagingConfigurationModel model)
    {
        if (model.LockDurationSeconds < model.HandlerTimeoutSeconds + ProcessingOptions.LeaseSafetyMarginSeconds)
            ModelState.AddModelError(nameof(model.LockDurationSeconds), T("Plugins.Messaging.InvalidLease").Value);
        if (!ModelState.IsValid)
            return View(model);

        var value = await settings.LoadSettingsAsync<MessagingSettings>(0);
        var updated = (MessagingSettings)((ISettings)value).Clone();
        updated.OutboxProcessingEnabled = model.OutboxProcessingEnabled;
        updated.InboxProcessingEnabled = model.InboxProcessingEnabled;
        updated.OutboxBatchSize = model.OutboxBatchSize;
        updated.InboxBatchSize = model.InboxBatchSize;
        updated.PollingIntervalSeconds = model.PollingIntervalSeconds;
        updated.MaxConcurrentHandlers = model.MaxConcurrentHandlers;
        updated.LockDurationSeconds = model.LockDurationSeconds;
        updated.HandlerTimeoutSeconds = model.HandlerTimeoutSeconds;
        updated.EnableAutomaticRetry = model.EnableAutomaticRetry;
        updated.EnablePartitionOrdering = model.EnablePartitionOrdering;
        updated.CleanupEnabled = model.CleanupEnabled;
        updated.CompletedRetentionDays = model.CompletedRetentionDays;
        updated.CancelledRetentionDays = model.CancelledRetentionDays;
        updated.AttemptHistoryRetentionDays = model.AttemptHistoryRetentionDays;
        updated.CleanupBatchSize = model.CleanupBatchSize;
        updated.StockNotificationBatchSize = model.StockNotificationBatchSize;
        updated.ListNotificationBatchSize = model.ListNotificationBatchSize;
        updated.NotificationPassSeconds = model.NotificationPassSeconds;
        updated.ListNotificationDailyLimit = model.ListNotificationDailyLimit;
        updated.ListNotificationCooldownHours = model.ListNotificationCooldownHours;
        updated.ListNotificationCleanupEnabled = model.ListNotificationCleanupEnabled;
        updated.ListNotificationRetentionDays = model.ListNotificationRetentionDays;
        await settings.SaveSettingsAsync(updated, 0);
        NotifySuccess(T("Admin.Common.DataSuccessfullySaved"));
        return RedirectToAction(nameof(Configure));
    }

    [HttpGet, LoadSetting, Permission(MessagingPermissions.Configure)]
    public IActionResult NotificationPolicy(CustomerNotificationSettings policy, int storeScope)
    {
        return View(new CustomerNotificationConfigurationModel
        {
            ExpectedStoreScope = storeScope,
            Enabled = policy.Enabled,
            OrderPlaced = policy.OrderPlaced,
            PaymentConfirmed = policy.PaymentConfirmed,
            OrderShipped = policy.OrderShipped,
            OrderDelivered = policy.OrderDelivered,
            OrderCancelled = policy.OrderCancelled,
            SmsEnabled = policy.SmsEnabled,
            OrderPlacedSms = policy.OrderPlacedSms,
            PaymentConfirmedSms = policy.PaymentConfirmedSms,
            OrderShippedSms = policy.OrderShippedSms,
            OrderDeliveredSms = policy.OrderDeliveredSms,
            OrderCancelledSms = policy.OrderCancelledSms,
            StockInApp = policy.StockInApp,
            StockSms = policy.StockSms,
            ListStockInApp = policy.ListStockInApp,
            ListPriceDropInApp = policy.ListPriceDropInApp,
            ListDiscountInApp = policy.ListDiscountInApp
        });
    }

    [HttpPost, ValidateAntiForgeryToken, SaveSetting, Permission(MessagingPermissions.Configure)]
    public IActionResult NotificationPolicy(CustomerNotificationConfigurationModel model,
        CustomerNotificationSettings policy, int storeScope)
    {
        if (model.ExpectedStoreScope != storeScope)
        {
            ModelState.AddModelError(string.Empty, T("Plugins.Messaging.Notifications.ScopeChanged").Value);
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        policy.Enabled = model.Enabled;
        policy.OrderPlaced = model.OrderPlaced;
        policy.PaymentConfirmed = model.PaymentConfirmed;
        policy.OrderShipped = model.OrderShipped;
        policy.OrderDelivered = model.OrderDelivered;
        policy.OrderCancelled = model.OrderCancelled;
        policy.SmsEnabled = model.SmsEnabled;
        policy.OrderPlacedSms = model.OrderPlacedSms;
        policy.PaymentConfirmedSms = model.PaymentConfirmedSms;
        policy.OrderShippedSms = model.OrderShippedSms;
        policy.OrderDeliveredSms = model.OrderDeliveredSms;
        policy.OrderCancelledSms = model.OrderCancelledSms;
        policy.StockInApp = model.StockInApp;
        policy.StockSms = model.StockSms;
        policy.ListStockInApp = model.ListStockInApp;
        policy.ListPriceDropInApp = model.ListPriceDropInApp;
        policy.ListDiscountInApp = model.ListDiscountInApp;
        // Native GlobalSetting persistence saves the epoch with the policy and scope overrides.
        policy.ListPolicyRevision = Guid.NewGuid().ToString("N");
        NotifySuccess(T("Admin.Common.DataSuccessfullySaved"));
        return RedirectToAction(nameof(NotificationPolicy));
    }

    private static void NormalizeGridCommand(GridCommand command)
    {
        command.Page = Math.Clamp(command.Page, 1, 100000);
        command.PageSize = Math.Clamp(command.PageSize, 1, 100);
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(MessageRowModel.Id), nameof(MessageRowModel.MessageType), nameof(MessageRowModel.Route),
            nameof(MessageRowModel.Status), nameof(MessageRowModel.Priority), nameof(MessageRowModel.AttemptCount),
            nameof(MessageRowModel.CreatedOnUtc), nameof(MessageRowModel.NextRetryOnUtc)
        };
        command.Sorting = (command.Sorting ?? new List<SortDescriptor>()).Where(x => x != null && allowed.Contains(x.Member)).Take(1).ToList();
        if (command.Sorting.Count == 0 || command.Sorting[0].Member != nameof(MessageRowModel.Id))
            command.Sorting.Add(new SortDescriptor { Member = nameof(MessageRowModel.Id), Descending = true });
    }

    private async Task SetActionPermissionsAsync()
    {
        ViewBag.CanRetry = await permissions.AuthorizeAsync(MessagingPermissions.Retry);
        ViewBag.CanCancel = await permissions.AuthorizeAsync(MessagingPermissions.Cancel);
        ViewBag.CanConfigure = await permissions.AuthorizeAsync(MessagingPermissions.Configure);
    }

    private static bool TryParseIds(string ids, out int[] parsed)
    {
        parsed = null;
        var parts = ids.Split(new[] { ',', ' ', '\r', '\n', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 100)
            return false;

        parsed = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out parsed[i]) || parsed[i] <= 0)
                return false;
        }

        return true;
    }

    private async Task<IActionResult> ChangeAsync(bool inbox, bool retry, string ids, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ids) || ids.Length > 1200 ||
            string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            return BadRequest(T("Plugins.Messaging.InvalidAction").Value);

        if (!TryParseIds(ids, out var parsed))
            return BadRequest(T("Plugins.Messaging.InvalidAction").Value);

        int actor = (workContext.CurrentImpersonator ?? workContext.CurrentCustomer)?.Id ?? 0;
        if (actor <= 0)
            return Forbid();
        int changed = await actions.ChangeAsync(inbox, retry, parsed, actor, reason, ct);
        NotifySuccess(T("Plugins.Messaging.ActionResult", changed, parsed.Distinct().Count() - changed));
        return RedirectToAction(nameof(Queue), new { inbox });
    }
}
